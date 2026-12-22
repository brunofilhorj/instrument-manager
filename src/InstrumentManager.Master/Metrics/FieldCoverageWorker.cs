using Npgsql;

namespace InstrumentManager.Master.Metrics;

/// <summary>
/// Renova a cobertura de campos por classe a cada <see cref="Interval"/>. Uma falha fica no log e a próxima volta
/// tenta de novo; até lá a métrica mantém a última medida.
/// </summary>
public sealed class FieldCoverageWorker(FieldCoverageMetrics metrics, ILogger<FieldCoverageWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await metrics.RefreshAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
            {
                logger.LogWarning("resolved_field does not exist yet. Field coverage waits for the Master schema.");
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Master failed to measure field coverage.");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
