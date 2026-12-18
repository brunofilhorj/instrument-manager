using InstrumentManager.Sources;

namespace InstrumentManager.Landing.Intake;

/// <summary>
/// Lê payloads dos diretórios configurados por fonte e os grava pelo caminho normal do Landing.
/// Varre cada diretório a cada <see cref="Interval"/>; um arquivo só sai de novo se o conteúdo mudar.
/// O checkpoint fica em memória: ao reiniciar, os arquivos são relidos e o Landing descarta o lote repetido.
/// </summary>
public sealed class DirectoryIntakeWorker(
    IEnumerable<IFileInstrumentSource> sources,
    RawReceivedSourceContext context,
    ILogger<DirectoryIntakeWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        foreach (var source in sources)
        {
            Directory.CreateDirectory(source.DirectoryPath);
            logger.LogInformation(
                "Landing reads {SourceId} payloads from {Directory}.",
                source.SourceId,
                source.DirectoryPath);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            foreach (var source in sources)
            {
                try
                {
                    await source.StartAsync(context, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Landing failed to read {SourceId}.", source.SourceId);
                }
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
