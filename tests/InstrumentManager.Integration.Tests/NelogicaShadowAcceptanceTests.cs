using System.Diagnostics.Metrics;
using System.Text.Json;
using System.Text.Json.Nodes;
using InstrumentManager.Admin.Api.Persistence;
using InstrumentManager.Admin.Api.Registry;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Normalizer;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Registry.Client;
using InstrumentManager.Integration.Tests.Registry;
using InstrumentManager.Sources.Inoa;
using InstrumentManager.Sources.Nelogica;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class NelogicaShadowAcceptanceTests(PostgresFixture postgres) : IAsyncLifetime, IDisposable
{
    private static readonly DateTimeOffset RecordedAt = new(2026, 12, 17, 18, 5, 0, TimeSpan.Zero);
    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-nelogica-" + Guid.NewGuid().ToString("n"));
    private string _connectionString = string.Empty;

    public async Task InitializeAsync() => _connectionString = await postgres.CreateIsolatedDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Enbr3f_shadow_records_two_divergences_and_does_not_change_query_or_instrument_events()
    {
        using var host = BuildNormalizerHost();
        await PrepareAsync(host);
        var profiles = host.Services.GetRequiredService<IRegistryCollection<SourceProfile>>().Find(KnownSources.Nelogica)!;
        Assert.False(profiles.Current.CanCreateInstruments);
        Assert.Equal(SourceMode.Shadow, Assert.Single(profiles.Current.Targets).Mode);

        var master = new MasterTestBed(_connectionString);
        var pump = host.Services.GetRequiredService<NormalizerPump>();
        var candidates = host.Services.GetRequiredService<CandidateChannel>();
        await StoreAsync("inoa", InoaFormats.Json, File.ReadAllBytes(InoaSamples.PathOf("equities.json")), "inoa-enbr3f");
        Assert.Equal(1, await pump.DrainAsync(CancellationToken.None));
        var inoaCandidate = Take(candidates, "ENBR3F");
        var instrumentId = Guid.Parse(inoaCandidate.Data.InstrumentId!);
        var activeClaims = inoaCandidate.Data.Claims
            .Select(claim => claim with { Mode = SourceMode.Active.ToString() })
            .Append(TextClaim("issuer.cnpj", "05000005000138", SourceMode.Active))
            .Append(NumberClaim("equity.lotSize", 100, SourceMode.Active))
            .ToArray();
        await master.ApplyAsync(instrumentId, RecordedAt, KnownSources.Inoa, activeClaims);

        using var api = new QueryApiFactory(_connectionString);
        var client = api.CreateClient();
        var queryBefore = await client.GetStringAsync("/instruments/by-alias?idType=TICKER&idValue=ENBR3F");
        var instrumentEventsBefore = await CountInstrumentEventsAsync(instrumentId);
        using var metrics = new ShadowCoverageCapture();

        await StoreAsync(
            KnownSources.Nelogica,
            NelogicaFormats.Json,
            File.ReadAllBytes(FixturePath("enbr3f.json")),
            "nelogica-enbr3f");
        Assert.Equal(1, await pump.DrainAsync(CancellationToken.None));
        var shadowCandidate = Take(candidates, "ENBR3F");
        Assert.Equal(instrumentId.ToString(), shadowCandidate.Data.InstrumentId);
        Assert.All(shadowCandidate.Data.Claims, claim => Assert.Equal("Shadow", claim.Mode));
        Assert.DoesNotContain(shadowCandidate.Data.Claims, claim => claim.Path == "lastPrice");

        await master.ApplyAsync(shadowCandidate);

        Assert.Equal(queryBefore, await client.GetStringAsync("/instruments/by-alias?idType=TICKER&idValue=ENBR3F"));
        Assert.Equal(instrumentEventsBefore, await CountInstrumentEventsAsync(instrumentId));
        Assert.Equal(1, metrics.MissingFor("issuer.cnpj"));
        Assert.Equal(2, await CountAsync(
            """
            SELECT count(*) FROM shadow_divergence
            WHERE instrument_id = @instrument_id AND path IN ('name', 'equity.lotSize')
            """,
            ("instrument_id", instrumentId)));
        Assert.Equal(0, await CountAsync(
            """
            SELECT count(*) FROM shadow_divergence
            WHERE instrument_id = @instrument_id AND path = 'issuer.cnpj'
            """,
            ("instrument_id", instrumentId)));
    }

    [Fact]
    public async Task Unknown_ticker_is_pending_and_unknown_type_is_quarantined_without_creating_instruments()
    {
        using var host = BuildNormalizerHost();
        await PrepareAsync(host);
        var pump = host.Services.GetRequiredService<NormalizerPump>();
        var candidates = host.Services.GetRequiredService<CandidateChannel>();
        var unknownType = JsonNode.Parse(File.ReadAllText(FixturePath("ticker-not-in-cadastro.json")))!.AsObject();
        unknownType["instrumentType"] = "bond";

        await StoreAsync(
            KnownSources.Nelogica,
            NelogicaFormats.Json,
            File.ReadAllBytes(FixturePath("ticker-not-in-cadastro.json")),
            "nelogica-unknown-ticker");
        await StoreAsync(
            KnownSources.Nelogica,
            NelogicaFormats.Json,
            JsonSerializer.SerializeToUtf8Bytes(unknownType),
            "nelogica-unknown-type");

        Assert.Equal(2, await pump.DrainAsync(CancellationToken.None));
        var pending = Take(candidates, "NLGX3");
        Assert.Null(pending.Data.InstrumentId);
        Assert.Equal(0, pending.Data.MatchScore);
        Assert.Equal(KnownSources.Nelogica, pending.Data.SourceId);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM pending_references WHERE source_system = 'nelogica'"));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM quarantine WHERE source_system = 'nelogica'"));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM instrument"));
        Assert.Equal(0, await CountAsync(
            "SELECT count(*) FROM instrument_aliases WHERE id_type = 'TICKER' AND id_value = 'NLGX3'"));
    }

    [Fact]
    public async Task Approved_active_profile_sends_nelogica_claims_to_approval()
    {
        var mutableProfile = new MutableSourceProfile(RegistryDefaults.NelogicaProfileForEnvironment("Local"));
        using var host = BuildNormalizerHost(mutableProfile);
        await PrepareAsync(host);
        var master = new MasterTestBed(_connectionString);
        var pump = host.Services.GetRequiredService<NormalizerPump>();
        var candidates = host.Services.GetRequiredService<CandidateChannel>();
        await StoreAsync(
            KnownSources.Inoa,
            InoaFormats.Json,
            File.ReadAllBytes(InoaSamples.PathOf("equities.json")),
            "inoa-active-enbr3f");
        Assert.Equal(1, await pump.DrainAsync(CancellationToken.None));
        var inoaCandidate = Take(candidates, "ENBR3F");
        var instrumentId = Guid.Parse(inoaCandidate.Data.InstrumentId!);
        await master.ApplyAsync(inoaCandidate);

        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await AdminSchema.ApplyAsync(dataSource);
        var registry = new RegistryStore(dataSource, TimeProvider.System);
        await registry.SeedAsync(RegistrySeed.FromDefaults("Local"));
        var activeProfile = new SourceProfile(
            KnownSources.Nelogica,
            canCreateInstruments: false,
            targets: [new SourceTarget(RegistryDefaults.PhaseKinds, pathPrefixes: [], SourceMode.Active)]);
        var proposal = new RegistryProposal(
            RegistryItemKind.SourceProfile,
            KnownSources.Nelogica,
            RegistryContentJson.Serialize(activeProfile),
            "alice",
            "Ativar cadastro da Nelogica.");
        var draft = RegistryTestBed.Succeeded(await registry.ProposeAsync(proposal));
        var pending = RegistryTestBed.Succeeded(await registry.SubmitAsync(draft.VersionId, "alice"));
        var approved = RegistryTestBed.Succeeded(await registry.ApproveAsync(pending.VersionId, "bob"));
        Assert.Equal(RegistryVersionStatus.Active, approved.Status);
        mutableProfile.Activate(activeProfile, approved.Number);

        await StoreAsync(
            KnownSources.Nelogica,
            NelogicaFormats.Json,
            File.ReadAllBytes(FixturePath("enbr3f.json")),
            "nelogica-active-enbr3f");
        Assert.Equal(1, await pump.DrainAsync(CancellationToken.None));
        Assert.False(candidates.TryRead(out _));
        Assert.Equal(1, await CountAsync(
            """
            SELECT count(*) FROM normalizer_outbox
            WHERE type = 'enrichment.received' AND payload->>'Type' = 'instrumentAttributes'
              AND payload->>'Mode' = 'Active' AND payload#>>'{References,0,InstrumentId}' = @instrument_id
            """,
            ("instrument_id", instrumentId.ToString())));

        // Reading the batch again in the Master is no way around the approval.
        await master.ReplayAsync("nelogica-active-enbr3f", _storagePath, mutableProfile);
        Assert.Equal(0, await CountAsync(
            "SELECT count(*) FROM claim WHERE instrument_id = @instrument_id AND source_id = 'nelogica'",
            ("instrument_id", instrumentId)));
    }

    public void Dispose()
    {
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
    }

    private IHost BuildNormalizerHost(IRegistryConfig<SourceProfile>? nelogicaProfile = null)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Local" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Normalizer"] = _connectionString,
            ["Normalizer:StoragePath"] = _storagePath,
            ["Normalizer:CandidateTransport"] = "Memory",
        });
        builder.Services.AddNormalizer(builder.Configuration, builder.Environment.EnvironmentName);
        if (nelogicaProfile is not null)
            builder.Services.AddSingleton<IRegistryCollection<SourceProfile>>(new FixedSourceProfiles(nelogicaProfile));
        return builder.Build();
    }

    private async Task PrepareAsync(IHost host)
    {
        await LandingSchema.ApplyAsync(_connectionString);
        var initializer = host.Services.GetServices<IHostedService>().OfType<NormalizerDatabaseInitializer>().Single();
        await initializer.StartAsync(CancellationToken.None);
        await new MasterTestBed(_connectionString).EnsureSchemaAsync();
    }

    private async Task StoreAsync(string sourceId, string format, byte[] payload, string batchId)
    {
        var storage = new LocalDiskRawStorage(_storagePath);
        var stored = await storage.PutAsync(payload, CancellationToken.None);
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await new RawBatchStore(dataSource).SaveAsync(
            new RawBatch(batchId, sourceId, format, stored.Hash, stored.ObjectUri, stored.Size, RecordedAt),
            CancellationToken.None);
    }

    private static EventEnvelope<InstrumentCandidate> Take(CandidateChannel bus, string ticker)
    {
        EventEnvelope<InstrumentCandidate>? found = null;
        while (bus.TryRead(out var candidate))
        {
            if (candidate!.Data.Identifiers.Any(identifier =>
                    identifier.IdType == nameof(IdentifierType.TICKER) && identifier.IdValue == ticker))
                found = candidate;
        }

        return found ?? throw new InvalidOperationException($"Candidate for {ticker} was not published.");
    }

    private async Task<long> CountInstrumentEventsAsync(Guid instrumentId) =>
        await CountAsync(
            """
            SELECT count(*) FROM outbox
            WHERE subject = @subject
              AND type = ANY(@types)
            """,
            ("subject", instrumentId.ToString()),
            ("types", new[]
            {
                EventTypes.InstrumentCreated,
                EventTypes.InstrumentUpdated,
                EventTypes.InstrumentStatusChanged,
                EventTypes.InstrumentState,
            }));

    private async Task<long> CountAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static CandidateClaim TextClaim(string path, string value, SourceMode mode) =>
        new(path, JsonSerializer.SerializeToElement(value), null, null, mode.ToString());

    private static CandidateClaim NumberClaim(string path, decimal value, SourceMode mode) =>
        new(path, JsonSerializer.SerializeToElement(value), null, null, mode.ToString());

    private static string FixturePath(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "tests", "fixtures", "nelogica", fileName);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Fixture {fileName} was not found from {AppContext.BaseDirectory}.");
    }

    private sealed class ShadowCoverageCapture : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly Dictionary<string, int> _missingByPath = new(StringComparer.Ordinal);

        public ShadowCoverageCapture()
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == "InstrumentManager.Master")
                    listener.EnableMeasurementEvents(instrument);
            };
            _listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
            {
                if (instrument.Name != "master.shadow.coverage")
                    return;

                string? path = null;
                var covered = true;
                foreach (var tag in tags)
                {
                    if (tag.Key == "field.path")
                        path = tag.Value as string;
                    else if (tag.Key == "covered" && tag.Value is bool value)
                        covered = value;
                }

                if (!covered && path is not null)
                    _missingByPath[path] = _missingByPath.GetValueOrDefault(path) + (int)measurement;
            });
            _listener.Start();
        }

        public int MissingFor(string path) => _missingByPath.GetValueOrDefault(path);

        public void Dispose() => _listener.Dispose();
    }

    private sealed class MutableSourceProfile(SourceProfile current) : IRegistryConfig<SourceProfile>
    {
        public SourceProfile Current { get; private set; } = current;

        public RegistryConfigOrigin Origin { get; private set; } = RegistryConfigOrigin.CodeDefault;

        public int? Version { get; private set; }

        public void Activate(SourceProfile profile, int version)
        {
            Current = profile;
            Origin = RegistryConfigOrigin.Registry;
            Version = version;
        }
    }
}
