using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Quality.Outbox;
using InstrumentManager.Quality.Persistence;
using Npgsql;

namespace InstrumentManager.Quality.Issues;

/// <summary>
/// Issues de curadoria. O conflito chega pelo <c>im.dq.v1</c>: uma issue aberta por instrumento e caminho,
/// idempotente pelo <c>EventId</c>. Atribuir, decidir e descartar gravam o histórico na mesma transação;
/// a decisão que o Master ou o Normalizer aplicam também grava o <c>dq.resolved</c> na outbox.
/// </summary>
public sealed class IssueStore(NpgsqlDataSource dataSource, TimeProvider clock)
{
    public async Task RecordConflictAsync(
        EventEnvelope<object> envelope,
        DqConflictDetected conflict,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(conflict);
        var incoming = Describe(envelope, conflict);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await BeginAsync(connection, transaction, incoming.EventId, envelope.Type, cancellationToken))
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        await IssueSql.LockPairAsync(connection, transaction, incoming.InstrumentId, incoming.Path, cancellationToken);
        var open = await IssueSql.LockOpenAsync(
            connection, transaction, incoming.InstrumentId, incoming.Path, cancellationToken);
        if (open is null)
            await OpenAsync(connection, transaction, incoming, cancellationToken);
        else
            await ObserveAsync(connection, transaction, open, incoming, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Closes the open issue of a conflict that no longer exists. Nothing is published: whoever cleared it knows.</summary>
    public async Task ClearConflictAsync(
        EventEnvelope<object> envelope,
        DqConflictCleared cleared,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(cleared);
        var eventId = Required(envelope.EventId, nameof(envelope.EventId));
        var instrumentId = Required(cleared.InstrumentId, nameof(cleared.InstrumentId));
        var path = Required(cleared.Path, nameof(cleared.Path));

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (await BeginAsync(connection, transaction, eventId, envelope.Type, cancellationToken))
        {
            await IssueSql.LockPairAsync(connection, transaction, instrumentId, path, cancellationToken);
            var open = await IssueSql.LockOpenAsync(connection, transaction, instrumentId, path, cancellationToken);
            if (open?.Category == cleared.Category)
            {
                var now = clock.GetUtcNow();
                await IssueSql.UpdateDecisionAsync(
                    connection,
                    transaction,
                    open with
                    {
                        Status = IssueStatus.Resolved,
                        UpdatedAt = now,
                        DecidedBy = IssueActors.System,
                        Decision = IssueDecisions.Cleared,
                    },
                    cancellationToken);
                await IssueSql.InsertEventAsync(
                    connection, transaction, open.IssueId, eventId, IssueActions.Resolved, IssueActors.System, now, cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IssueDetail?> GetAsync(Guid issueId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var detail = await ReadDetailAsync(connection, transaction, issueId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return detail;
    }

    public async Task<IReadOnlyList<Issue>> ListAsync(IssueFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await IssueSql.ListAsync(connection, filter, cancellationToken);
    }

    public Task<IssueCommandResult> AssignAsync(
        Guid issueId,
        string? actor,
        string? assignee,
        CancellationToken cancellationToken) =>
        ChangeAsync(issueId, issue =>
        {
            var error = IssueWorkflow.Assign(issue.Status, actor, assignee);
            return error is null
                ? ChangeStep.Assign(actor!.Trim(), assignee!.Trim())
                : ChangeStep.Fail(error);
        }, cancellationToken);

    public Task<IssueCommandResult> DecideAsync(Guid issueId, CurationChoice choice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choice);
        return ChangeAsync(issueId, issue =>
        {
            var result = IssueWorkflow.Decide(issue, choice);
            return result.IsSuccess
                ? ChangeStep.Close(choice.Actor!.Trim(), result.Outcome!, IssueActions.Resolved)
                : ChangeStep.Fail(result.Error!);
        }, cancellationToken);
    }

    /// <summary>
    /// One item of a batch approval. An item nobody took is assigned to who decides it, in the same transaction; one
    /// that is with somebody else is refused.
    /// </summary>
    public Task<IssueCommandResult> DecideInBatchAsync(Guid issueId, CurationChoice choice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choice);
        return ChangeAsync(issueId, issue =>
        {
            var takes = issue.Status is IssueStatus.Open && !string.IsNullOrWhiteSpace(choice.Actor);
            var actor = choice.Actor?.Trim();
            var result = IssueWorkflow.Decide(
                takes ? issue with { Status = IssueStatus.Assigned, Assignee = actor } : issue, choice);
            if (!result.IsSuccess)
                return ChangeStep.Fail(result.Error!);

            var step = ChangeStep.Close(actor!, result.Outcome!, IssueActions.Resolved);
            return takes ? step with { Assignee = actor } : step;
        }, cancellationToken);
    }

    public Task<IssueCommandResult> DismissAsync(
        Guid issueId,
        string? actor,
        string? quarantineId,
        CancellationToken cancellationToken) =>
        ChangeAsync(issueId, issue =>
        {
            var result = IssueWorkflow.Dismiss(issue, actor, quarantineId);
            return result.IsSuccess
                ? ChangeStep.Close(actor!.Trim(), result.Outcome!, IssueActions.Dismissed)
                : ChangeStep.Fail(result.Error!);
        }, cancellationToken);

    private async Task<IssueCommandResult> ChangeAsync(
        Guid issueId,
        Func<Issue, ChangeStep> change,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var issue = await IssueSql.LockAsync(connection, transaction, issueId, cancellationToken);
        if (issue is null)
            return IssueCommandResult.Fail(IssueError.NotFound(issueId));

        var step = change(issue);
        if (step.Error is not null)
            return IssueCommandResult.Fail(step.Error);

        var now = clock.GetUtcNow();
        if (step.Assignee is not null)
            await IssueSql.UpdateAssignmentAsync(connection, transaction, issueId, step.Assignee, now, cancellationToken);
        if (step.Outcome is not null)
        {
            if (step.Assignee is not null)
                await IssueSql.InsertEventAsync(
                    connection, transaction, issueId, eventId: null, IssueActions.Assigned, step.Actor!, now, cancellationToken);
            await CloseAsync(connection, transaction, issue, step.Actor!, step.Outcome, now, cancellationToken);
        }

        await IssueSql.InsertEventAsync(
            connection, transaction, issueId, eventId: null, step.Action!, step.Actor!, now, cancellationToken);
        var detail = await ReadDetailAsync(connection, transaction, issueId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return IssueCommandResult.Ok(detail!);
    }

    private async Task CloseAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Issue issue,
        string actor,
        CurationOutcome outcome,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var closed = issue with
        {
            Status = outcome.Status,
            UpdatedAt = now,
            DecidedBy = actor,
            Decision = outcome.Decision,
            WinningClaimId = BlankToNull(outcome.WinningClaimId),
            DecisionValue = outcome.Value,
            ValidTo = outcome.ValidTo,
            TargetInstrumentId = outcome.TargetInstrumentId,
            DecisionReason = outcome.Reason,
        };
        await IssueSql.UpdateDecisionAsync(connection, transaction, closed, cancellationToken);
        if (outcome.Publish)
            await OutboxSql.InsertAsync(connection, transaction, ResolvedEvent.Create(closed, outcome, actor, now), cancellationToken);
    }

    private async Task OpenAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IncomingConflict incoming,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var issue = new Issue(
            Guid.CreateVersion7(),
            incoming.InstrumentId,
            incoming.Path,
            incoming.Category,
            IssueStatus.Open,
            incoming.Criticality,
            incoming.InstrumentKind,
            incoming.Reason,
            incoming.Claims,
            Assignee: null,
            now,
            now,
            incoming.EventId,
            incoming.CorrelationId,
            DecidedBy: null,
            Decision: null,
            WinningClaimId: null,
            DecisionValue: null,
            ValidTo: null,
            TargetInstrumentId: null,
            SlaStage: null,
            incoming.InstrumentName,
            incoming.EnrichmentItemId,
            CanCreateInstrument: incoming.CanCreateInstrument,
            Incoming: incoming.Incoming,
            QuarantineId: incoming.QuarantineId);
        await IssueSql.InsertAsync(connection, transaction, issue, cancellationToken);
        await IssueSql.InsertEventAsync(
            connection, transaction, issue.IssueId, incoming.EventId, IssueActions.Opened, IssueActors.System, now, cancellationToken);
    }

    private async Task ObserveAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Issue open,
        IncomingConflict incoming,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var observed = open with
        {
            Category = incoming.Category,
            Criticality = incoming.Criticality,
            InstrumentKind = incoming.InstrumentKind,
            // Evento antigo, sem o nome, não apaga o que já se sabe.
            InstrumentName = incoming.InstrumentName ?? open.InstrumentName,
            Reason = incoming.Reason,
            Claims = incoming.Claims,
            EnrichmentItemId = incoming.EnrichmentItemId,
            CanCreateInstrument = incoming.CanCreateInstrument,
            Incoming = incoming.Incoming,
            QuarantineId = incoming.QuarantineId,
            UpdatedAt = now,
        };
        await IssueSql.UpdateObservationAsync(connection, transaction, observed, cancellationToken);
        await IssueSql.InsertEventAsync(
            connection,
            transaction,
            open.IssueId,
            incoming.EventId,
            IssueActions.ConflictObserved,
            IssueActors.System,
            now,
            cancellationToken);
    }

    private async Task<IssueDetail?> ReadDetailAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid issueId,
        CancellationToken cancellationToken)
    {
        var issue = await IssueSql.LockAsync(connection, transaction, issueId, cancellationToken);
        if (issue is null)
            return null;

        var events = await IssueSql.ListEventsAsync(connection, transaction, issueId, cancellationToken);
        return new IssueDetail(issue, events);
    }

    private async Task<bool> BeginAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string eventId,
        string eventType,
        CancellationToken cancellationToken) =>
        await ConsumedEventSql.TryBeginAsync(
            connection, transaction, eventId, eventType, clock.GetUtcNow(), cancellationToken);

    private static IncomingConflict Describe(EventEnvelope<object> envelope, DqConflictDetected conflict)
    {
        var eventId = Required(envelope.EventId, nameof(envelope.EventId));
        var instrumentId = Required(conflict.InstrumentId, nameof(conflict.InstrumentId));
        var path = Required(conflict.Path, nameof(conflict.Path));
        var reason = Required(conflict.Reason, nameof(conflict.Reason));
        return new IncomingConflict(
            eventId,
            instrumentId,
            path,
            conflict.Category,
            conflict.Criticality,
            BlankToNull(conflict.InstrumentKind),
            reason,
            conflict.Claims ?? [],
            BlankToNull(envelope.CorrelationId),
            BlankToNull(conflict.InstrumentName),
            BlankToNull(conflict.EnrichmentItemId),
            conflict.CanCreateInstrument,
            conflict.Incoming,
            BlankToNull(conflict.QuarantineId));
    }

    private static string Required(string? value, string name)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new InvalidOperationException($"'{name}' é obrigatório no evento de conflito.");

        return trimmed;
    }

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record IncomingConflict(
        string EventId,
        string InstrumentId,
        string Path,
        DqCategory Category,
        Criticality? Criticality,
        string? InstrumentKind,
        string Reason,
        IReadOnlyList<DisputedClaim> Claims,
        string? CorrelationId,
        string? InstrumentName,
        string? EnrichmentItemId,
        bool CanCreateInstrument,
        JsonElement? Incoming,
        string? QuarantineId);

    private sealed record ChangeStep(string? Actor, string? Action, string? Assignee, CurationOutcome? Outcome, IssueError? Error)
    {
        public static ChangeStep Assign(string actor, string assignee) =>
            new(actor, IssueActions.Assigned, assignee, null, null);

        public static ChangeStep Close(string actor, CurationOutcome outcome, string action) =>
            new(actor, action, null, outcome, null);

        public static ChangeStep Fail(IssueError error) =>
            new(null, null, null, null, error);
    }
}
