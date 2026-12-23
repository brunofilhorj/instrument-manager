using InstrumentManager.Normalizer.Pipeline;
using Npgsql;

namespace InstrumentManager.Normalizer;

/// <summary>
/// Devolve à fila um lote em quarentena, ou à espera de nova tentativa, com as tentativas zeradas.
/// </summary>
public static class RetryCommand
{
    public const string Help =
        """
        retry — Devolve à fila um lote que falhou no Normalizer.

        O lote em quarentena, ou à espera de nova tentativa, volta com as tentativas zeradas
        e é lido na próxima volta do Normalizer. Corrija a causa antes: o lote que falhar de novo
        repete o ciclo de tentativas e volta para a quarentena.

        Uso:
          retry --batch <id>
          retry --help

        Configuração: ConnectionStrings:Normalizer.
        """;

    public static async Task<int> ExecuteAsync(
        string[] args,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(configuration);

        if (args is ["--help" or "-h"])
        {
            Console.WriteLine(Help);
            return 0;
        }

        if (args is not ["--batch", var batchId] || string.IsNullOrWhiteSpace(batchId))
        {
            Console.Error.WriteLine(Help);
            return 1;
        }

        var connectionString = configuration.GetConnectionString("Normalizer");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Console.Error.WriteLine("Connection string 'Normalizer' ausente.");
            return 1;
        }

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var attempts = new BatchAttempts(
            dataSource,
            BatchRetryOptions.From(configuration.GetSection(BatchRetryOptions.Section)),
            TimeProvider.System);
        if (!await attempts.RetryAsync(batchId.Trim(), cancellationToken))
        {
            Console.Error.WriteLine($"O lote {batchId} não está em repetição nem em quarentena.");
            return 1;
        }

        Console.WriteLine($"Lote {batchId} devolvido à fila.");
        return 0;
    }
}
