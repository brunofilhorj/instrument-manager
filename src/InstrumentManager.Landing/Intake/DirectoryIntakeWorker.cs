using InstrumentManager.Sources;
using InstrumentManager.Sources.Inoa;

namespace InstrumentManager.Landing.Intake;

/// <summary>
/// Lê payloads do Inoa de um diretório (<c>Landing:InputDirectory</c>) e os grava pelo caminho normal do Landing.
/// Varre o diretório a cada <see cref="Interval"/>; um arquivo só sai de novo se o conteúdo mudar.
/// O checkpoint fica em memória: ao reiniciar, os arquivos são relidos e o Landing descarta o lote repetido.
/// </summary>
public sealed class DirectoryIntakeWorker(
    InoaFileSource source,
    RawReceivedSourceContext context,
    ILogger<DirectoryIntakeWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Directory.CreateDirectory(source.DirectoryPath);
        logger.LogInformation("Landing reads Inoa payloads from {Directory}.", source.DirectoryPath);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await source.StartAsync(context, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // O checkpoint do arquivo que falhou não foi gravado: ele volta na próxima varredura.
                logger.LogError(exception, "Landing failed to read {Directory}.", source.DirectoryPath);
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
