using InstrumentManager.Domain;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Master.ReadModel;
using InstrumentManager.Normalizer.Identity;
using Npgsql;

namespace InstrumentManager.Master;

/// <summary>
/// Recalcula a survivorship a partir do objeto imutável do Landing.
/// </summary>
public static class ReprojectCommand
{
    public const string Help =
        """
        reproject — Recalcula a survivorship a partir do Landing.

        O comando relê o payload gravado, mapeia de novo e reaplica os candidatos.
        Não cria claim que não esteja nesse payload. Rodar outra vez é idempotente:
        não nasce ResolvedField novo nem evento novo.

        Uso:
          reproject --batch <batchId>
          reproject --instrument <instrumentId>
          reproject --help

        --batch        Lote em raw_batches. A data do lote é o 'hoje' do mapeador.
        --instrument   Instrumento já correlacionado. Os lotes saem do correlation_id da outbox.
        --help         Mostra este texto.

        Configuração: ConnectionStrings:Master e Master:StoragePath.
        """;

    public static async Task<int> ExecuteAsync(
        string[] args,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(configuration);

        if (args.Length == 0 || args.Any(arg => arg is "--help" or "-h"))
        {
            Console.WriteLine(Help);
            return args.Length == 0 ? 1 : 0;
        }

        string? batchId = null;
        Guid? instrumentId = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--batch" when i + 1 < args.Length:
                    batchId = args[++i];
                    break;
                case "--instrument" when i + 1 < args.Length:
                    if (!Guid.TryParse(args[++i], out var parsed))
                    {
                        Console.Error.WriteLine("O instrumento precisa ser um UUID.");
                        Console.Error.WriteLine(Help);
                        return 1;
                    }

                    instrumentId = parsed;
                    break;
                default:
                    Console.Error.WriteLine($"Argumento não reconhecido: {args[i]}");
                    Console.Error.WriteLine(Help);
                    return 1;
            }
        }

        if (batchId is null && instrumentId is null)
        {
            Console.Error.WriteLine(Help);
            return 1;
        }

        var reprojector = Create(configuration);
        var result = batchId is null
            ? await reprojector.ReplayInstrumentAsync(instrumentId!.Value, cancellationToken)
            : await reprojector.ReplayBatchAsync(batchId, instrumentId, cancellationToken);

        Console.WriteLine(
            $"Reprojetados {result.Applied} candidatos. Instrumentos: {string.Join(", ", result.InstrumentIds)}.");
        return 0;
    }

    public static Reprojector Create(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Master");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'Master' ausente.");

        var storagePath = configuration["Master:StoragePath"];
        if (string.IsNullOrWhiteSpace(storagePath))
            throw new InvalidOperationException("Master:StoragePath ausente.");

        var dataSource = NpgsqlDataSource.Create(connectionString);
        var time = TimeProvider.System;
        return new Reprojector(
            dataSource,
            new LocalDiskRawStorage(storagePath),
            new RawBatchStore(dataSource),
            new IdentityResolver(dataSource, new InMemoryAliasCache(), time),
            new CandidateApplier(
                dataSource,
                new SurvivorshipEngine(),
                SeededFieldPolicy.Load(),
                new InstrumentReadProjector(),
                new InstrumentStateReader(),
                time),
            time);
    }
}
