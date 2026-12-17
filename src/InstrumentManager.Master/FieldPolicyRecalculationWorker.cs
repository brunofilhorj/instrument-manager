using InstrumentManager.Master.Pipeline;

namespace InstrumentManager.Master;

/// <summary>
/// Roda o recálculo por política na subida (retoma o que parou e pede a versão carregada, se nova) e a cada
/// versão nova da política de campo. Uma rodada que falha é tentada de novo depois de <see cref="RetryDelay"/>.
/// </summary>
public sealed class FieldPolicyRecalculationWorker(
    FieldPolicyRecalculator recalculator,
    FieldPolicyChangeSignal signal,
    ILogger<FieldPolicyRecalculationWorker> logger) : BackgroundService
{
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (await TryRunAsync(stoppingToken))
                    await signal.WaitAsync(stoppingToken);
                else
                    await Task.Delay(RetryDelay, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Parada do host.
        }
    }

    private async Task<bool> TryRunAsync(CancellationToken stoppingToken)
    {
        try
        {
            await recalculator.RunAsync(stoppingToken);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Master failed to recalculate the register after a field policy change.");
            return false;
        }
    }
}
