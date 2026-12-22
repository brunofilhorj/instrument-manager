using Microsoft.Extensions.Options;

namespace InstrumentManager.Admin.Api.EventLog;

/// <summary>
/// Deletes event log entries past <see cref="EventLogOptions.RetentionDays"/> once an hour.
/// A failure is logged and the next round tries again.
/// </summary>
public sealed class EventLogRetentionWorker(
    EventLogStore store,
    IOptions<EventLogOptions> options,
    TimeProvider time,
    ILogger<EventLogRetentionWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var cutoff = time.GetUtcNow().AddDays(-options.Value.RetentionDays);
                var deleted = await store.PurgeAsync(cutoff, stoppingToken);
                if (deleted > 0)
                    logger.LogInformation("Deleted {Count} event log entries older than {Cutoff}.", deleted, cutoff);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Event log retention failed.");
            }

            await Task.Delay(Interval, time, stoppingToken);
        }
    }
}
