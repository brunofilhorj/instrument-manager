using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Enrichment;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Enrichment.Handlers;
using InstrumentManager.Enrichment.Persistence;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sdk.Enrichers;
using Npgsql;

namespace InstrumentManager.Enrichment.Pipeline;

/// <summary>
/// Takes each item from received to applied, waiting for approval or refused: schema, rules of the type, policy and
/// effect, all in one transaction. Items of the same key are handled one at a time.
/// </summary>
public sealed class EnrichmentPipeline(
    NpgsqlDataSource dataSource,
    IRegistryCollection<EnrichmentType> types,
    IRegistryCollection<EnrichmentPolicy> policies,
    EnrichmentHandlers handlers,
    TimeProvider time,
    ILogger<EnrichmentPipeline> logger)
{
    public async Task ReceiveAsync(EventEnvelope<EnrichmentReceived> envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var received = envelope.Data ?? throw new InvalidOperationException("The event has no data.");
        var type = types.Find(received.Type)?.Current
            ?? throw new InvalidOperationException($"Enrichment type '{received.Type}' is not registered.");
        var now = time.GetUtcNow();
        var item = new EnrichmentItem(
            Guid.CreateVersion7(),
            received.SourceId,
            type.Name,
            received.SchemaVersion,
            received.ItemKey,
            received.Operation,
            received.References,
            received.ObservedAt,
            received.Payload,
            now);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ItemSql.LockKeyAsync(transaction, item.Key, cancellationToken);
        if (!await ItemSql.TryBeginAsync(transaction, envelope.EventId, now, cancellationToken))
            return;

        var outcome = await HandleAsync(
            transaction, type, item, Enum.Parse<SourceMode>(received.Mode), envelope, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        EnrichmentMetrics.Record(item, outcome);
        logger.LogInformation("Enrichment item {ItemKey}: {Outcome}.", item.Key, outcome);
    }

    private async Task<string> HandleAsync(
        NpgsqlTransaction transaction,
        EnrichmentType type,
        EnrichmentItem item,
        SourceMode mode,
        EventEnvelope<EnrichmentReceived> envelope,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var hash = ItemComparison.ContentHash(item);
        if (type.Shape is EnrichmentShape.Series
            && await ItemSql.ObservationExistsAsync(transaction, item, hash, cancellationToken))
        {
            return Outcomes.Repeated;
        }

        var history = await ItemSql.HistoryAsync(transaction, item, cancellationToken);
        var validation = Validate(type, item, history, now);
        if (mode is SourceMode.Active && validation.Validity is not EnrichmentValidity.Invalid)
        {
            var repeats = ItemComparison.Compare(type.Shape, hash, history);
            var known = repeats switch
            {
                ItemComparison.Repeats.Applied => history.Applied,
                ItemComparison.Repeats.Pending => history.Pending,
                ItemComparison.Repeats.Declined => history.Declined,
                _ => null,
            };
            if (known is not null)
            {
                // The source went back to what it said before. A late delivery is not a change of mind.
                if (known != history.Pending && history.Pending?.Item.ObservedAt <= item.ObservedAt)
                    await SupersedeAsync(transaction, history.Pending, now, cancellationToken);

                await ItemSql.RenewAsync(transaction, known, item.ObservedAt, now, cancellationToken);
                return Outcomes.Repeated;
            }
        }

        if (ItemComparison.OutOfOrder(type.Shape, item, history) is { } outOfOrder)
            validation = ValidationResult.Invalid([.. validation.Reasons, outOfOrder]);

        var policy = policies.Find(type.Name);
        var approval = policy?.Current.ApprovalFor(item.SourceId, KindsOf(item), item.Operation)
            ?? EnrichmentPolicy.WithoutRule(item.Operation);
        var decision = EnrichmentDecider.Decide(mode, approval, validation.Validity);
        var stored = new StoredItem(
            item,
            hash,
            mode,
            EnrichmentStates.After(decision.Action),
            validation.Validity,
            decision.Expected,
            validation.Reasons,
            approval,
            policy?.Version,
            envelope.CorrelationId,
            envelope.EventId);
        return await SettleAsync(transaction, type, stored, history, now, cancellationToken);
    }

    private async Task<string> SettleAsync(
        NpgsqlTransaction transaction,
        EnrichmentType type,
        StoredItem stored,
        KeyHistory history,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        switch (stored.State)
        {
            case EnrichmentState.Applied:
                await SupersedeAsync(transaction, history.Pending, now, cancellationToken);
                stored = stored with { Version = await ItemSql.NextVersionAsync(transaction, stored.Item, cancellationToken) };
                await ItemSql.InsertAsync(transaction, stored, now, cancellationToken);
                await ApplyAsync(transaction, type, stored, now, cancellationToken);
                break;
            case EnrichmentState.PendingApproval:
                await SupersedeAsync(transaction, history.Pending, now, cancellationToken);
                await ItemSql.InsertAsync(transaction, stored, now, cancellationToken);
                break;
            default:
                // The same refusal, or the same Shadow result, says nothing new.
                var last = await ItemSql.LatestAsync(transaction, stored.Item, stored.State, cancellationToken);
                if (last is not null && IsSameResult(last, stored))
                {
                    await ItemSql.RenewAsync(transaction, last, stored.Item.ObservedAt, now, cancellationToken);
                    return Outcomes.Repeated;
                }

                await ItemSql.InsertAsync(transaction, stored, now, cancellationToken);
                if (stored.State is EnrichmentState.Rejected)
                    await EnqueueRejectedAsync(transaction, stored, now, cancellationToken);
                break;
        }

        return stored.State.ToString();
    }

    private ValidationResult Validate(EnrichmentType type, EnrichmentItem item, KeyHistory history, DateTimeOffset now)
    {
        if (type.SchemaOf(item.SchemaVersion) is not { } schema)
            return ValidationResult.Invalid($"schemaVersion {item.SchemaVersion} não é aceita pelo tipo {type.Name}.");
        if (item.Operation is EnrichmentOperation.Upsert && schema.Check(item.Payload) is { Count: > 0 } problems)
            return ValidationResult.Invalid(problems);

        return handlers.For(type).Validate(item, new EnrichmentContext(type, history.Applied?.Item, now));
    }

    private async Task ApplyAsync(
        NpgsqlTransaction transaction,
        EnrichmentType type,
        StoredItem stored,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var item = stored.Item;
        var work = WorkOf(transaction, stored, now);
        await handlers.For(type).ApplyAsync(item, work, cancellationToken);
        await work.EnqueueAsync(
            EventTypes.EnrichmentApplied,
            item.Key,
            new EnrichmentApplied(
                item.ItemId.ToString(),
                item.SourceId,
                item.Type,
                item.SchemaVersion,
                item.ItemKey,
                item.Operation,
                item.InstrumentIds,
                stored.Version!.Value,
                item.ObservedAt,
                stored.Reasons,
                stored.DecidedBy),
            cancellationToken);
    }

    private static Task EnqueueRejectedAsync(
        NpgsqlTransaction transaction, StoredItem stored, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var item = stored.Item;
        return WorkOf(transaction, stored, now).EnqueueAsync(
            EventTypes.EnrichmentRejected,
            item.Key,
            new EnrichmentRejected(
                item.ItemId.ToString(),
                item.SourceId,
                item.Type,
                item.SchemaVersion,
                item.ItemKey,
                item.Operation,
                item.InstrumentIds,
                item.ObservedAt,
                stored.Reasons,
                stored.DecidedBy),
            cancellationToken);
    }

    /// <summary>What waited for approval is no longer what the source says.</summary>
    private static async Task SupersedeAsync(
        NpgsqlTransaction transaction, StoredItem? pending, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (pending is not null)
            await ItemSql.MoveAsync(transaction, pending, pending with { State = EnrichmentState.Superseded }, now, cancellationToken);
    }

    private static bool IsSameResult(StoredItem last, StoredItem stored) =>
        last.ContentHash == stored.ContentHash
        && last.Expected == stored.Expected
        && last.Reasons.SequenceEqual(stored.Reasons, StringComparer.Ordinal);

    private static EnrichmentTransaction WorkOf(NpgsqlTransaction transaction, StoredItem stored, DateTimeOffset now) =>
        new(transaction, stored.Version ?? 0, stored.BatchId, stored.CauseEventId, now);

    private static InstrumentKind[] KindsOf(EnrichmentItem item) =>
        item.References
            .Select(reference => reference.InstrumentKind)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Select(Enum.Parse<InstrumentKind>)
            .ToArray();

    private static class Outcomes
    {
        public const string Repeated = "Repeated";
    }
}
