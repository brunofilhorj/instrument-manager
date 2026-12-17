using InstrumentManager.Master.Pipeline;
using InstrumentManager.Master.ReadModel;
using Npgsql;

namespace InstrumentManager.Master;

/// <summary>
/// Republica o <c>instrument.state</c> atual de todos os instrumentos publicados, sem criar versão.
/// </summary>
public static class PublishStateCommand
{
    public const string Help =
        """
        publish-state — Republica o instrument.state atual de cada instrumento publicado.

        Lê o modelo de leitura e grava na outbox um state por instrumento que não está Pending.
        Não cria versão nem altera campo resolvido. O EventId deriva do instrumento e da versão,
        então rodar de novo sem versão nova não grava outra mensagem. O OutboxWorker publica
        no tópico compactado im.instrument.state.v1.

        Uso:
          publish-state
          publish-state --help

        Configuração: ConnectionStrings:Master.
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

        if (args.Length > 0)
        {
            Console.Error.WriteLine($"Argumento não reconhecido: {args[0]}");
            Console.Error.WriteLine(Help);
            return 1;
        }

        await using var dataSource = CreateDataSource(configuration);
        var result = await Create(dataSource).PublishAsync(cancellationToken);
        Console.WriteLine(
            $"{result.Enqueued} state(s) gravado(s) na outbox. Instrumentos publicados: {result.Instruments}.");
        return 0;
    }

    public static StatePublisher Create(NpgsqlDataSource dataSource) =>
        new(dataSource, new InstrumentStateReader(), TimeProvider.System);

    private static NpgsqlDataSource CreateDataSource(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Master");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'Master' ausente.");

        return NpgsqlDataSource.Create(connectionString);
    }
}
