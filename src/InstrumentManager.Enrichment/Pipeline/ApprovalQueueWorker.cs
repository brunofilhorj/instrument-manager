using InstrumentManager.Telemetry;
using Npgsql;

namespace InstrumentManager.Enrichment.Pipeline;

/// <summary>Measures the approval queue every <see cref="Interval"/>, for <see cref="ApprovalQueueMetrics"/>.</summary>
public sealed class ApprovalQueueWorker(
    NpgsqlDataSource dataSource,
    ApprovalQueueMetrics metrics,
    TimeProvider time,
    ILogger<ApprovalQueueWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    public async Task MeasureAsync(CancellationToken cancellationToken)
    {
        // Received: observations of a series that wait for the decision on another one.
        await using var command = dataSource.CreateCommand(
            """
            SELECT source_id, type, count(*), min(received_at)
            FROM enrichment_item
            WHERE state IN ('PendingApproval', 'Received')
            GROUP BY source_id, type
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var now = time.GetUtcNow();
        var queue = new List<Backlog>();
        while (await reader.ReadAsync(cancellationToken))
            queue.Add(new Backlog(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), now - reader.GetFieldValue<DateTimeOffset>(3)));
        metrics.Record(queue);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await MeasureAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Enrichment failed to measure the approval queue.");
            }

            await Task.Delay(Interval, time, stoppingToken);
        }
    }
}
