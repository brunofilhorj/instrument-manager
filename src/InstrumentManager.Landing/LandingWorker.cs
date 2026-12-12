using InstrumentManager.Landing.Pipeline;

namespace InstrumentManager.Landing;

/// <summary>
/// Host do Landing. O loop fica no <see cref="LandingPump"/>; aqui só entra o ciclo de vida do processo.
/// </summary>
public sealed class LandingWorker(LandingPump pump, ILogger<LandingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await pump.RunAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Landing stopped reading raw.received.");
            throw;
        }
    }
}
