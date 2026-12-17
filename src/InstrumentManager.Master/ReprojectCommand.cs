using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Master.ReadModel;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Registry.Client;
using Microsoft.Extensions.Logging.Abstractions;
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

        Configuração: ConnectionStrings:Master, Master:StoragePath e, opcional, Master:Registry
        (a política de campo vem do Registry; sem ele, vale a semente do código).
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

        var policy = await LoadFieldPolicyAsync(configuration, cancellationToken);
        Console.WriteLine($"Política de campo: {policy.Origin}, versão {policy.Version?.ToString() ?? "-"}.");
        var reprojector = Create(configuration, policy);
        var result = batchId is null
            ? await reprojector.ReplayInstrumentAsync(instrumentId!.Value, cancellationToken)
            : await reprojector.ReplayBatchAsync(batchId, instrumentId, cancellationToken);

        Console.WriteLine(
            $"Reprojetados {result.Applied} candidatos. Instrumentos: {string.Join(", ", result.InstrumentIds)}.");
        return 0;
    }

    /// <summary>Reprojetor com a política de campo informada (a do Registry, ou o padrão do código nos testes).</summary>
    public static Reprojector Create(IConfiguration configuration, IRegistryConfig<FieldPolicySet> policy)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(policy);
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
                policy,
                new InstrumentReadProjector(),
                new InstrumentStateReader(),
                time),
            time);
    }

    /// <summary>
    /// Mesma cascata do host (Registry → cópia local → padrão do código), numa carga só: o comando não fica
    /// esperando mudanças. Sem <c>Master:Registry</c>, vale a semente do código.
    /// </summary>
    public static async Task<IRegistryConfig<FieldPolicySet>> LoadFieldPolicyAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var options = RegistryClientOptions.From(configuration.GetSection(MasterServiceCollectionExtensions.RegistrySection));
        if (options is null)
            return new CodeDefaultRegistryConfig<FieldPolicySet>(RegistryItems.FieldPolicySet);

        var policy = new RegistryConfig<FieldPolicySet>(
            RegistryItems.FieldPolicySet,
            RegistryApiClient.For(options),
            new RegistryLocalCopy(options.LocalCopyDirectory, NullLogger<RegistryLocalCopy>.Instance),
            NullLogger<RegistryConfig<FieldPolicySet>>.Instance);
        await policy.LoadAsync(cancellationToken);
        return policy;
    }
}
