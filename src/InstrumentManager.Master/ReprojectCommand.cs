using System.Globalization;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Master.ReadModel;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources;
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
          reproject --source <id> [--since <yyyy-MM-dd>]
          reproject --help

        --batch        Lote em raw_batches. A data do lote é o 'hoje' do mapeador.
        --instrument   Instrumento já correlacionado. Os lotes saem do correlation_id da outbox.
        --source       Todos os lotes da fonte no Landing.
        --since        Data UTC inclusiva para limitar os lotes de --source.
        --help         Mostra este texto.

        Vale o perfil vigente da fonte: claim fora dos alvos Active e Shadow não é aplicado.
        Claim Active de fonte que não cria instrumento também não: ele passa pela aprovação.

        Configuração: ConnectionStrings:Master, Master:StoragePath e, opcional, Master:Registry
        (a política de campo e os perfis de fonte vêm do Registry; sem ele, vale a semente do código).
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
        string? sourceId = null;
        Guid? instrumentId = null;
        DateOnly? since = null;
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
                case "--source" when i + 1 < args.Length:
                    sourceId = args[++i];
                    if (string.IsNullOrWhiteSpace(sourceId))
                    {
                        Console.Error.WriteLine("A fonte não pode ser vazia.");
                        Console.Error.WriteLine(Help);
                        return 1;
                    }

                    break;
                case "--since" when i + 1 < args.Length:
                    var date = args[++i];
                    if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
                    {
                        Console.Error.WriteLine("A data precisa estar no formato yyyy-MM-dd.");
                        Console.Error.WriteLine(Help);
                        return 1;
                    }

                    since = parsedDate;
                    break;
                default:
                    Console.Error.WriteLine($"Argumento não reconhecido: {args[i]}");
                    Console.Error.WriteLine(Help);
                    return 1;
            }
        }

        var selectors = (batchId is null ? 0 : 1)
            + (instrumentId is null ? 0 : 1)
            + (sourceId is null ? 0 : 1);
        if (selectors != 1 || (since is not null && sourceId is null))
        {
            Console.Error.WriteLine(Help);
            return 1;
        }

        var policy = await LoadFieldPolicyAsync(configuration, cancellationToken);
        Console.WriteLine($"Política de campo: {policy.Origin}, versão {policy.Version?.ToString() ?? "-"}.");
        var profiles = await LoadSourceProfilesAsync(configuration, cancellationToken);
        var reprojector = Create(configuration, policy, profiles);
        var result = sourceId is not null
            ? await ReplaySourceAsync(reprojector, profiles, sourceId, since, cancellationToken)
            : batchId is null
                ? await reprojector.ReplayInstrumentAsync(instrumentId!.Value, cancellationToken)
                : await reprojector.ReplayBatchAsync(batchId, instrumentId, cancellationToken);

        Console.WriteLine(
            $"Reprojetados {result.Applied} candidatos. Instrumentos: {string.Join(", ", result.InstrumentIds)}.");
        if (result.Skipped > 0)
            Console.WriteLine($"Itens sem instrumento, não aplicados (conflito, pendência ou dado obrigatório ausente): {result.Skipped}.");
        return 0;
    }

    private static async Task<ReprojectResult> ReplaySourceAsync(
        Reprojector reprojector,
        IRegistryCollection<SourceProfile> profiles,
        string sourceId,
        DateOnly? since,
        CancellationToken cancellationToken)
    {
        var sourceProfile = profiles.Find(sourceId)
            ?? throw new InvalidOperationException($"No source profile is registered for '{sourceId}'.");
        Console.WriteLine(
            $"Perfil da fonte {sourceProfile.Current.SourceId}: {sourceProfile.Origin}, versão {sourceProfile.Version?.ToString() ?? "-"}.");
        return await reprojector.ReplaySourceAsync(sourceId, since, cancellationToken);
    }

    /// <summary>Reprojetor com a política de campo e os perfis informados (os do Registry, ou os padrões do código nos testes).</summary>
    public static Reprojector Create(
        IConfiguration configuration,
        IRegistryConfig<FieldPolicySet> policy,
        IRegistryCollection<SourceProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(profiles);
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
            MapperRegistry.Discover(),
            profiles,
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

    /// <summary>Os perfis de todas as fontes, com a mesma cascata da política e numa carga só.</summary>
    public static async Task<IRegistryCollection<SourceProfile>> LoadSourceProfilesAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var environmentName = configuration["DOTNET_ENVIRONMENT"]
            ?? configuration["ASPNETCORE_ENVIRONMENT"]
            ?? "Production";
        var set = RegistryItems.SourceProfiles(environmentName);
        var options = RegistryClientOptions.From(configuration.GetSection(MasterServiceCollectionExtensions.RegistrySection));
        if (options is null)
            return new CodeDefaultRegistryCollection<SourceProfile>(set);

        var profiles = new RegistryCollection<SourceProfile>(
            set,
            RegistryApiClient.For(options),
            new RegistryLocalCopy(options.LocalCopyDirectory, NullLogger<RegistryLocalCopy>.Instance),
            NullLoggerFactory.Instance);
        await profiles.LoadAsync(cancellationToken);
        return profiles;
    }
}
