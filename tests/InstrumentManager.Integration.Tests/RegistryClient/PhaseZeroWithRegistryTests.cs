using System.Net;
using System.Text.Json;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Integration.Tests.Registry;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Master;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Normalizer;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources.Inoa;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace InstrumentManager.Integration.Tests.RegistryClient;

/// <summary>
/// T-14 da Fase 1: Normalizer e Master leem perfil, política e retenção do Registry. Com o Admin.Api de verdade
/// (semeado com os padrões da Fase 0), o pipeline publica o mesmo cadastro; sem o Registry, valem os padrões do código.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class PhaseZeroWithRegistryTests(PostgresFixture postgres) : IAsyncLifetime
{
    private static readonly DateTimeOffset RecordedAt = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);

    private static readonly (string BatchId, string FileName)[] LandedBatches =
    [
        ("batch-equities", "equities.json"),
        ("batch-cdb", "cdb-cdbr260086u.json"),
    ];

    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-registry-hosts-" + Guid.NewGuid().ToString("n"));
    private readonly TemporaryDirectory _localCopies = new();
    private string _connectionString = string.Empty;
    private AdminApiFactory _api = null!;

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.CreateIsolatedDatabaseAsync();
        _api = new AdminApiFactory(await postgres.CreateIsolatedDatabaseAsync());
    }

    public async Task DisposeAsync()
    {
        await _api.DisposeAsync();
        _localCopies.Dispose();
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
    }

    [Fact]
    public async Task With_the_registry_the_pipeline_publishes_the_phase_zero_register()
    {
        using var normalizer = BuildNormalizerHost(withRegistry: true);
        using var master = BuildMasterHost(withRegistry: true);
        await LoadRegistryAsync(normalizer);
        await LoadRegistryAsync(master);

        await IngestAsync(normalizer, master);

        Assert.Equal(("Equity", "CDB"), (await KindByAliasAsync("TICKER", "ENBR3F"), await KindByAliasAsync("CETIP_CODE", "CDBR260086U")));
        AssertFromRegistry(normalizer.Services.GetRequiredService<IRegistryCollection<SourceProfile>>().Find(RegistryDefaults.InoaProfile.SourceId)!);
        AssertFromRegistry(master.Services.GetRequiredService<IRegistryConfig<FieldPolicySet>>());
        AssertFromRegistry(master.Services.GetRequiredService<IRegistryConfig<RetentionPolicy>>());
    }

    [Fact]
    public async Task Without_the_registry_the_hosts_use_the_code_defaults()
    {
        using var normalizer = BuildNormalizerHost(withRegistry: false);
        using var master = BuildMasterHost(withRegistry: false);

        await IngestAsync(normalizer, master);

        Assert.Equal("CDB", await KindByAliasAsync("CETIP_CODE", "CDBR260086U"));
        var profile = normalizer.Services.GetRequiredService<IRegistryCollection<SourceProfile>>().Find(RegistryDefaults.InoaProfile.SourceId)!;
        var policy = master.Services.GetRequiredService<IRegistryConfig<FieldPolicySet>>();
        var retention = master.Services.GetRequiredService<IRegistryConfig<RetentionPolicy>>();
        Assert.All([profile.Origin, policy.Origin, retention.Origin], origin => Assert.Equal(RegistryConfigOrigin.CodeDefault, origin));
        Assert.Same(RegistryDefaults.InoaProfile, profile.Current);
        Assert.Same(RegistryDefaults.FieldPolicySet, policy.Current);
        Assert.Equal(RegistryDefaults.CandidateInboxDays, retention.Current.CandidateInboxDays);
    }

    private static void AssertFromRegistry<T>(IRegistryConfig<T> config) =>
        Assert.Equal((RegistryConfigOrigin.Registry, (int?)1), (config.Origin, config.Version));

    private static Task LoadRegistryAsync(IHost host) =>
        host.Services.GetRequiredService<RegistryConfigCatalog>().LoadAllAsync(CancellationToken.None);

    /// <summary>Grava os lotes no Landing, drena o Normalizer e o Master pela <c>candidate_inbox</c>.</summary>
    private async Task IngestAsync(IHost normalizer, IHost master)
    {
        await LandingSchema.ApplyAsync(_connectionString);
        await StartInitializerAsync<NormalizerDatabaseInitializer>(normalizer);
        await StartInitializerAsync<MasterDatabaseInitializer>(master);
        foreach (var (batchId, fileName) in LandedBatches)
            await LandAsync(batchId, fileName);

        await normalizer.Services.GetRequiredService<NormalizerPump>().DrainAsync(CancellationToken.None);
        await master.Services.GetRequiredService<CandidateInbox>().DrainAsync(CancellationToken.None);
    }

    private IHost BuildNormalizerHost(bool withRegistry) =>
        BuildHost(
            NormalizerServiceCollectionExtensions.RegistrySection,
            withRegistry,
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Normalizer"] = _connectionString,
                ["Normalizer:StoragePath"] = _storagePath,
                ["Normalizer:CandidateTransport"] = nameof(CandidateTransport.Inbox),
            },
            builder => builder.Services.AddNormalizer(builder.Configuration));

    private IHost BuildMasterHost(bool withRegistry) =>
        BuildHost(
            MasterServiceCollectionExtensions.RegistrySection,
            withRegistry,
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Master"] = _connectionString,
                ["Master:StoragePath"] = _storagePath,
            },
            builder => builder.Services.AddMaster(builder.Configuration));

    /// <summary>
    /// Com o Registry, o host aponta para o Admin.Api em memória: o <see cref="RegistryApiClient"/> registrado
    /// antes prevalece sobre o que o host montaria com o <c>BaseAddress</c>.
    /// </summary>
    private IHost BuildHost(
        string registrySection,
        bool withRegistry,
        Dictionary<string, string?> settings,
        Action<HostApplicationBuilder> addHost)
    {
        var builder = Host.CreateApplicationBuilder();
        if (withRegistry)
        {
            settings[$"{registrySection}:BaseAddress"] = "http://admin-api.test/";
            settings[$"{registrySection}:LocalCopyDirectory"] = Path.Combine(_localCopies.Path, registrySection.Replace(':', '-'));
            builder.Services.AddSingleton(new RegistryApiClient(_api.CreateClient()));
        }

        builder.Configuration.AddInMemoryCollection(settings);
        addHost(builder);
        return builder.Build();
    }

    private static Task StartInitializerAsync<TInitializer>(IHost host)
        where TInitializer : IHostedService =>
        host.Services.GetServices<IHostedService>().OfType<TInitializer>().Single().StartAsync(CancellationToken.None);

    private async Task LandAsync(string batchId, string fileName)
    {
        var payload = await File.ReadAllBytesAsync(InoaSamples.PathOf(fileName));
        var stored = await new LocalDiskRawStorage(_storagePath).PutAsync(payload, CancellationToken.None);
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await new RawBatchStore(dataSource).SaveAsync(
            new RawBatch(batchId, "inoa", InoaFormats.Json, stored.Hash, stored.ObjectUri, stored.Size, RecordedAt),
            CancellationToken.None);
    }

    private async Task<string?> KindByAliasAsync(string idType, string idValue)
    {
        using var queryApi = new QueryApiFactory(_connectionString);
        using var response = await queryApi.CreateClient().GetAsync($"/instruments/by-alias?idType={idType}&idValue={idValue}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return Assert.Single(body.RootElement.GetProperty("instruments").EnumerateArray()).GetProperty("kind").GetString();
    }
}
