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

        var cause = new Cause(envelope.CorrelationId, envelope.EventId, now);
        var outcome = await HandleAsync(
            transaction, type, item, Enum.Parse<SourceMode>(received.Mode), cause, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        EnrichmentMetrics.Record(item, outcome);
        logger.LogInformation("Enrichment item {ItemKey}: {Outcome}.", item.Key, outcome);
    }

    private async Task<string> HandleAsync(
        NpgsqlTransaction transaction,
        EnrichmentType type,
        EnrichmentItem item,
        SourceMode mode,
        Cause cause,
        CancellationToken cancellationToken)
    {
        var hash = ItemComparison.ContentHash(item);
        if (type.Shape is EnrichmentShape.Series
            && await ItemSql.ObservationExistsAsync(transaction, item, hash, cancellationToken))
        {
            return Outcomes.Repeated;
        }

        var history = await ItemSql.HistoryAsync(transaction, item, cancellationToken);
        var validation = Validate(type, item, history, cause.Now);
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
                    await WithdrawAsync(transaction, history.Pending, cause, cancellationToken);

                await ItemSql.RenewAsync(transaction, known, item.ObservedAt, cause.Now, cancellationToken);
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
            cause.CorrelationId,
            cause.EventId);
        return await SettleAsync(transaction, type, stored, history, cause, cancellationToken);
    }

    private async Task<string> SettleAsync(
        NpgsqlTransaction transaction,
        EnrichmentType type,
        StoredItem stored,
        KeyHistory history,
        Cause cause,
        CancellationToken cancellationToken)
    {
        switch (stored.State)
        {
            case EnrichmentState.Applied:
                await WithdrawAsync(transaction, history.Pending, cause, cancellationToken);
                stored = stored with { Version = await ItemSql.NextVersionAsync(transaction, stored.Item, cancellationToken) };
                await ItemSql.InsertAsync(transaction, stored, cause.Now, cancellationToken);
                await ApplyAsync(transaction, type, stored, cause, cancellationToken);
                break;
            case EnrichmentState.PendingApproval:
                // The new conflict updates the open issue, which now is about this item.
                if (history.Pending is not null)
                    await SupersedeAsync(transaction, history.Pending, cause, cancellationToken);
                await ItemSql.InsertAsync(transaction, stored, cause.Now, cancellationToken);
                await WorkOf(transaction, cause).EnqueueAsync(
                    EventTypes.DqConflictDetected,
                    stored.Item.Key,
                    ApprovalIssue.Opened(type, stored, history.Applied),
                    cancellationToken);
                break;
            default:
                // The same refusal, or the same Shadow result, says nothing new.
                var last = await ItemSql.LatestAsync(transaction, stored.Item, stored.State, cancellationToken);
                if (last is not null && IsSameResult(last, stored))
                {
                    await ItemSql.RenewAsync(transaction, last, stored.Item.ObservedAt, cause.Now, cancellationToken);
                    return Outcomes.Repeated;
                }

                await ItemSql.InsertAsync(transaction, stored, cause.Now, cancellationToken);
                if (stored.State is EnrichmentState.Rejected)
                    await EnqueueRejectedAsync(transaction, stored, cause, cancellationToken);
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

    /// <summary>A person decided an item that was waiting. A decision about an item that no longer waits changes nothing.</summary>
    public async Task DecideAsync(EventEnvelope<DqResolved> envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var resolved = envelope.Data ?? throw new InvalidOperationException("The event has no data.");
        if (!Guid.TryParse(resolved.EnrichmentItemId, out var itemId))
            throw new InvalidOperationException("The decision does not say which item it is about.");

        var cause = new Cause(envelope.CorrelationId, envelope.EventId, time.GetUtcNow());
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ItemSql.LockKeyAsync(transaction, resolved.InstrumentId, cancellationToken);
        if (!await ItemSql.TryBeginAsync(transaction, envelope.EventId, cause.Now, cancellationToken))
            return;

        var pending = await ItemSql.FindAsync(transaction, itemId, cancellationToken);
        if (pending is null || pending.Item.Key != resolved.InstrumentId || pending.State is not EnrichmentState.PendingApproval)
        {
            await transaction.CommitAsync(cancellationToken);
            logger.LogWarning(
                "Decision about item {ItemId} of {ItemKey} ignored: it is {State}.",
                itemId,
                resolved.InstrumentId,
                pending?.State.ToString() ?? "unknown");
            return;
        }

        var decided = await DecideAsync(transaction, pending, resolved, cause, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        EnrichmentMetrics.Record(decided.Item, decided.State.ToString());
        logger.LogInformation("Enrichment item {ItemKey}: {Outcome}.", decided.Item.Key, decided.State);
    }

    private async Task<StoredItem> DecideAsync(
        NpgsqlTransaction transaction,
        StoredItem pending,
        DqResolved resolved,
        Cause cause,
        CancellationToken cancellationToken)
    {
        var decided = pending with { DecidedBy = resolved.DecidedBy, DecidedAt = cause.Now };
        switch (resolved.Decision)
        {
            case DqResolved.Approve:
                var type = types.Find(pending.Item.Type)?.Current
                    ?? throw new InvalidOperationException($"Enrichment type '{pending.Item.Type}' is not registered.");
                decided = decided with
                {
                    State = EnrichmentState.Applied,
                    Version = await ItemSql.NextVersionAsync(transaction, pending.Item, cancellationToken),
                };
                await ItemSql.MoveAsync(transaction, pending, decided, cause.Now, cancellationToken);
                await ApplyAsync(transaction, type, decided, cause, cancellationToken);
                return decided;
            case DqResolved.Decline:
                decided = decided with
                {
                    State = EnrichmentState.Declined,
                    Reasons = resolved.Reason is null ? pending.Reasons : [.. pending.Reasons, resolved.Reason],
                };
                await ItemSql.MoveAsync(transaction, pending, decided, cause.Now, cancellationToken);
                await EnqueueRejectedAsync(transaction, decided, cause, cancellationToken);
                return decided;
            default:
                throw new InvalidOperationException($"Decision '{resolved.Decision}' does not apply to an enrichment item.");
        }
    }

    private async Task ApplyAsync(
        NpgsqlTransaction transaction,
        EnrichmentType type,
        StoredItem stored,
        Cause cause,
        CancellationToken cancellationToken)
    {
        var item = stored.Item;
        var work = WorkOf(transaction, cause, stored.Version!.Value);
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
        NpgsqlTransaction transaction, StoredItem stored, Cause cause, CancellationToken cancellationToken)
    {
        var item = stored.Item;
        return WorkOf(transaction, cause).EnqueueAsync(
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

    private static Task SupersedeAsync(
        NpgsqlTransaction transaction, StoredItem pending, Cause cause, CancellationToken cancellationToken) =>
        ItemSql.MoveAsync(
            transaction, pending, pending with { State = EnrichmentState.Superseded }, cause.Now, cancellationToken);

    /// <summary>What waited for approval is no longer what the source says, and nothing waits in its place.</summary>
    private static async Task WithdrawAsync(
        NpgsqlTransaction transaction, StoredItem? pending, Cause cause, CancellationToken cancellationToken)
    {
        if (pending is null)
            return;

        await SupersedeAsync(transaction, pending, cause, cancellationToken);
        await WorkOf(transaction, cause).EnqueueAsync(
            EventTypes.DqConflictCleared,
            pending.Item.Key,
            ApprovalIssue.Cleared(pending.Item),
            cancellationToken);
    }

    private static bool IsSameResult(StoredItem last, StoredItem stored) =>
        last.ContentHash == stored.ContentHash
        && last.Expected == stored.Expected
        && last.Reasons.SequenceEqual(stored.Reasons, StringComparer.Ordinal);

    private static EnrichmentTransaction WorkOf(NpgsqlTransaction transaction, Cause cause, long version = 0) =>
        new(transaction, version, cause.CorrelationId, cause.EventId, cause.Now);

    private static InstrumentKind[] KindsOf(EnrichmentItem item) =>
        item.References
            .Select(reference => reference.InstrumentKind)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Select(Enum.Parse<InstrumentKind>)
            .ToArray();

    /// <summary>The event being handled, which every write and every event that comes out of it refer to.</summary>
    private sealed record Cause(string? CorrelationId, string EventId, DateTimeOffset Now);

    private static class Outcomes
    {
        public const string Repeated = "Repeated";
    }
}
