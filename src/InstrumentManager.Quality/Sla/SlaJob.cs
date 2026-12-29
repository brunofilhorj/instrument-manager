using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Quality.Issues;
using InstrumentManager.Quality.Notifications;
using InstrumentManager.Quality.Persistence;
using InstrumentManager.Registry.Client;
using Npgsql;

namespace InstrumentManager.Quality.Sla;

/// <summary>
/// Job de SLA e frescor: escala issues abertas pela <see cref="CurationSla"/>, notifica os destinatários
/// da etapa e abre issue <see cref="DqCategory.SourceFreshness"/> quando a fonte passa do prazo do perfil.
/// </summary>
public sealed class SlaJob(
    NpgsqlDataSource dataSource,
    TimeProvider clock,
    IRegistryConfig<CurationSla> sla,
    IRegistryCollection<SourceProfile> profiles,
    NotificationStore notifier,
    QualitySlaMetrics metrics,
    ILogger<SlaJob> logger)
{
    public const string FreshnessPath = "freshness";

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await EscalateAsync(now, cancellationToken);
        var freshness = await CheckFreshnessAsync(now, cancellationToken);
        await PublishMetricsAsync(freshness, cancellationToken);
    }

    private async Task EscalateAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var open = await IssueSql.ListOpenAsync(connection, transaction, cancellationToken);
        foreach (var issue in open)
        {
            InstrumentKind? kind = TryKind(issue.InstrumentKind, out var known) ? known : null;
            // Um item de enriquecimento pode não ter classe, ou ter várias: vale a regra que cobre todas.
            if (kind is null && issue.Category is not DqCategory.EnrichmentApproval)
                continue;

            var due = SlaEvaluator.NewlyReached(
                issue.OpenedAt, now, sla.Current, issue.Criticality, kind, issue.SlaStage);
            if (due.Count == 0)
                continue;

            foreach (var step in due)
            {
                foreach (var draft in SlaRecipients.DraftsFor(issue, step))
                    await notifier.NotifyAsync(connection, transaction, draft, cancellationToken);

                await IssueSql.InsertEventAsync(
                    connection,
                    transaction,
                    issue.IssueId,
                    eventId: null,
                    IssueActions.Escalated,
                    IssueActors.System,
                    now,
                    cancellationToken);
            }

            await IssueSql.UpdateSlaStageAsync(
                connection, transaction, issue.IssueId, due[^1].Stage, now, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<FreshnessResult> CheckFreshnessAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var delayed = new Dictionary<string, long>(StringComparer.Ordinal);
        var lag = new Dictionary<string, TimeSpan>(StringComparer.Ordinal);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        if (!await RawBatchesExistAsync(connection, cancellationToken))
        {
            logger.LogWarning("raw_batches is missing. Freshness SLA waits for the Landing schema.");
            return new FreshnessResult(delayed, lag);
        }

        foreach (var profile in profiles.All.Select(config => config.Current))
        {
            var lastBatchAt = await LastBatchAtAsync(connection, profile.SourceId, cancellationToken);
            var overdue = SourceFreshness.IsOverdue(lastBatchAt, profile.FreshnessSla, now);
            delayed[profile.SourceId] = overdue ? 1 : 0;
            if (lastBatchAt is { } recorded)
                lag[profile.SourceId] = now - recorded;
            if (overdue && profile.FreshnessSla is { } limit)
            {
                var reason = FreshnessReason.Describe(profile.SourceId, lastBatchAt, limit);
                await OpenFreshnessIssueAsync(profile, lastBatchAt, reason, now, cancellationToken);
            }
        }

        return new FreshnessResult(delayed, lag);
    }

    private async Task OpenFreshnessIssueAsync(
        SourceProfile profile,
        DateTimeOffset? lastBatchAt,
        string reason,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await IssueSql.LockPairAsync(connection, transaction, profile.SourceId, FreshnessPath, cancellationToken);
        var open = await IssueSql.LockOpenAsync(
            connection, transaction, profile.SourceId, FreshnessPath, cancellationToken);
        if (open is not null)
        {
            // A issue segue a mesma, mas o último arquivo ou o prazo podem ter mudado desde a abertura.
            if (open.Reason != reason)
                await IssueSql.UpdateReasonAsync(connection, transaction, open.IssueId, reason, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        // O curador já descartou esta mesma parada: só um arquivo novo, seguido de outro atraso, abre issue de novo.
        // Descarte feito com a fonte em dia não conta, porque não era sobre a parada atual.
        var dismissedAt = await IssueSql.LastDismissedAtAsync(
            connection, transaction, profile.SourceId, FreshnessPath, cancellationToken);
        if (dismissedAt is { } dismissed && SourceFreshness.IsOverdue(lastBatchAt, profile.FreshnessSla, dismissed))
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        var issue = new Issue(
            Guid.CreateVersion7(),
            profile.SourceId,
            FreshnessPath,
            DqCategory.SourceFreshness,
            IssueStatus.Open,
            Criticality: null,
            InstrumentKind: null,
            reason,
            Claims: [],
            Assignee: null,
            now,
            now,
            CauseEventId: $"freshness:{profile.SourceId}:{now:O}",
            CorrelationId: null,
            DecidedBy: null,
            Decision: null,
            WinningClaimId: null,
            DecisionValue: null,
            ValidTo: null,
            TargetInstrumentId: null,
            SlaStage: null);
        await IssueSql.InsertAsync(connection, transaction, issue, cancellationToken);
        await IssueSql.InsertEventAsync(
            connection, transaction, issue.IssueId, eventId: null, IssueActions.Opened, IssueActors.System, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Opened freshness issue {IssueId} for source {SourceId}.", issue.IssueId, profile.SourceId);
    }

    private async Task PublishMetricsAsync(
        FreshnessResult freshness,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var byStage = await IssueSql.CountOpenBySlaStageAsync(connection, cancellationToken);
        var conflicts = await IssueSql.CountOpenConflictsByCriticalityAsync(connection, cancellationToken);
        metrics.Record(new QualityMetricsSnapshot(byStage, freshness.Delayed, freshness.Lag, conflicts));
    }

    private static async Task<bool> RawBatchesExistAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT to_regclass('raw_batches') IS NOT NULL", connection);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false);
    }

    private static async Task<DateTimeOffset?> LastBatchAtAsync(
        NpgsqlConnection connection,
        string sourceId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT MAX(recorded_at) FROM raw_batches WHERE source_id = @sourceId",
            connection);
        command.Parameters.AddWithValue("sourceId", sourceId);
        var scalar = await command.ExecuteScalarAsync(cancellationToken);
        return scalar is DateTimeOffset recorded ? recorded
            : scalar is DateTime utc ? new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc))
            : null;
    }

    private sealed record FreshnessResult(
        IReadOnlyDictionary<string, long> Delayed,
        IReadOnlyDictionary<string, TimeSpan> Lag);

    private static bool TryKind(string? raw, out InstrumentKind kind)
    {
        kind = default;
        return !string.IsNullOrWhiteSpace(raw) && Enum.TryParse(raw.Trim(), ignoreCase: true, out kind) && Enum.IsDefined(kind);
    }
}
