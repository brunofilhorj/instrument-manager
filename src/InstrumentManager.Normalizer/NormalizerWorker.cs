using InstrumentManager.Normalizer.Pipeline;
using Npgsql;

namespace InstrumentManager.Normalizer;

/// <summary>
/// Host do Normalizer. O trabalho está no <see cref="NormalizerPump"/>; aqui só o ciclo de leitura.
/// </summary>
public sealed class NormalizerWorker(NormalizerPump pump, ILogger<NormalizerWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var drained = await pump.DrainAsync(stoppingToken);
                if (drained > 0)
                    logger.LogInformation("Normalized {Count} raw batches.", drained);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
            {
                logger.LogWarning("raw_batches ainda não existe. O Landing precisa gravar o schema antes.");
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Normalizer failed to drain raw.stored.");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
