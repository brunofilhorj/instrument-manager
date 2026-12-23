using System.Text.Json;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Master;
using InstrumentManager.Normalizer;
using InstrumentManager.Normalizer.Persistence;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Registry.Client;
using InstrumentManager.Sources.Inoa;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class ReprojectCommandTests(PostgresFixture postgres) : IAsyncLifetime, IDisposable
{
    private readonly string _storage = Path.Combine(Path.GetTempPath(), "im-reproject-" + Guid.NewGuid().ToString("n"));
    private string _connectionString = string.Empty;

    public async Task InitializeAsync() => _connectionString = await postgres.CreateIsolatedDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public void Help_documents_idempotent_replay_from_landing()
    {
        Assert.Contains("idempotente", ReprojectCommand.Help, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--batch", ReprojectCommand.Help, StringComparison.Ordinal);
        Assert.Contains("--instrument", ReprojectCommand.Help, StringComparison.Ordinal);
        Assert.Contains("--source", ReprojectCommand.Help, StringComparison.Ordinal);
        Assert.Contains("--since", ReprojectCommand.Help, StringComparison.Ordinal);
        Assert.Contains("Landing", ReprojectCommand.Help, StringComparison.Ordinal);
        Assert.Contains("Não cria claim", ReprojectCommand.Help, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Replaying_the_cdb_batch_does_not_add_resolved_fields_or_events()
    {
        await LandingSchema.ApplyAsync(_connectionString);
        await IdentitySchema.ApplyAsync(_connectionString);
        await NormalizerSchema.ApplyAsync(_connectionString);
        var bytes = await File.ReadAllBytesAsync(Sample("cdb-cdbr260086u.json"));
        var storage = new LocalDiskRawStorage(_storage);
        var stored = await storage.PutAsync(bytes, CancellationToken.None);
        var recordedAt = new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);
        const string batchId = "batch-reproject-cdbr260086u";
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await new RawBatchStore(dataSource).SaveAsync(
            new RawBatch(batchId, "inoa", InoaFormats.Json, stored.Hash, stored.ObjectUri, stored.Size, recordedAt),
            CancellationToken.None);

        var configuration = Configuration();
        var reprojector = ReprojectCommand.Create(
            configuration,
            await ReprojectCommand.LoadFieldPolicyAsync(configuration, CancellationToken.None),
            await ReprojectCommand.LoadSourceProfilesAsync(configuration, CancellationToken.None));
        var first = await reprojector.ReplayBatchAsync(batchId, null, CancellationToken.None);
        var instrumentId = Assert.Single(first.InstrumentIds);
        var resolved = await CountAsync(instrumentId, "resolved_field", "instrument_id");
        var events = await CountAsync(instrumentId, "outbox", "subject");
        var claims = await CountAsync(instrumentId, "claim", "instrument_id");
        Assert.True(claims > 0);
        Assert.True(resolved > 0);
        Assert.True(events > 0);

        var second = await reprojector.ReplayBatchAsync(batchId, null, CancellationToken.None);
        var byInstrument = await reprojector.ReplayInstrumentAsync(instrumentId, CancellationToken.None);

        Assert.Equal(first.Applied, second.Applied);
        Assert.Equal(instrumentId, Assert.Single(byInstrument.InstrumentIds));
        Assert.Equal(claims, await CountAsync(instrumentId, "claim", "instrument_id"));
        Assert.Equal(resolved, await CountAsync(instrumentId, "resolved_field", "instrument_id"));
        Assert.Equal(events, await CountAsync(instrumentId, "outbox", "subject"));
    }

    [Fact]
    public async Task Reprojecting_an_active_source_replays_retained_batches_since_the_utc_date()
    {
        var offProfile = new SourceProfile(KnownSources.Inoa, canCreateInstruments: true, targets: []);
        using var normalizer = BuildNormalizerHost(offProfile);
        await PrepareNormalizerAsync(normalizer);

        var bytes = await File.ReadAllBytesAsync(Sample("cdb-cdbr260086u.json"));
        const string earlierBatchId = "batch-reproject-source-before-since";
        const string selectedBatchId = "batch-reproject-source-since";
        var earlierRecordedAt = new DateTimeOffset(2026, 12, 16, 15, 0, 0, TimeSpan.Zero);
        var selectedRecordedAt = new DateTimeOffset(2026, 12, 17, 15, 0, 0, TimeSpan.Zero);
        await StoreBatchAsync(earlierBatchId, earlierRecordedAt, bytes);
        await StoreBatchAsync(selectedBatchId, selectedRecordedAt, bytes);

        var pump = normalizer.Services.GetRequiredService<NormalizerPump>();
        Assert.Equal(2, await pump.DrainAsync(CancellationToken.None));
        Assert.False(normalizer.Services.GetRequiredService<CandidateChannel>().TryRead(out _));
        await using (var dataSource = NpgsqlDataSource.Create(_connectionString))
        {
            var batches = new RawBatchStore(dataSource);
            Assert.NotNull(await batches.FindAsync(earlierBatchId, CancellationToken.None));
            Assert.NotNull(await batches.FindAsync(selectedBatchId, CancellationToken.None));
        }

        Assert.Equal(0, (await BatchClaimInfoAsync(earlierBatchId)).Count);
        Assert.Equal(0, (await BatchClaimInfoAsync(selectedBatchId)).Count);

        var registryDirectory = Path.Combine(_storage, "registry");
        var localCopy = new RegistryLocalCopy(registryDirectory, NullLogger<RegistryLocalCopy>.Instance);
        var profileKey = RegistryItemKey.ForSourceProfile(KnownSources.Inoa);
        await localCopy.SaveAsync(
            profileKey,
            new RegistryActiveVersion(1, JsonSerializer.SerializeToElement(offProfile, RegistryContent.Options)),
            CancellationToken.None);

        Assert.Equal(
            0,
            await ReprojectCommand.ExecuteAsync(
                ["--source", KnownSources.Inoa, "--since", "2026-12-17"],
                Configuration(registryDirectory),
                CancellationToken.None));
        Assert.Equal(0, (await BatchClaimInfoAsync(selectedBatchId)).Count);

        await localCopy.SaveAsync(
            profileKey,
            new RegistryActiveVersion(
                2,
                JsonSerializer.SerializeToElement(RegistryDefaults.InoaProfile, RegistryContent.Options)),
            CancellationToken.None);

        var exitCode = await ReprojectCommand.ExecuteAsync(
            ["--source", KnownSources.Inoa, "--since", "2026-12-17"],
            Configuration(registryDirectory),
            CancellationToken.None);

        Assert.Equal(0, exitCode);
        Assert.Equal(0, (await BatchClaimInfoAsync(earlierBatchId)).Count);
        var replayed = await BatchClaimInfoAsync(selectedBatchId);
        Assert.True(replayed.Count > 0);
        Assert.Equal<DateTimeOffset?>(selectedRecordedAt, replayed.ObservedAt);

        Assert.Equal(
            0,
            await ReprojectCommand.ExecuteAsync(
                ["--source", KnownSources.Inoa, "--since", "2026-12-17"],
                Configuration(registryDirectory),
                CancellationToken.None));
        Assert.Equal(replayed, await BatchClaimInfoAsync(selectedBatchId));
    }

    private IConfiguration Configuration(string? registryDirectory = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Master"] = _connectionString,
            ["Master:StoragePath"] = _storage,
        };
        if (registryDirectory is not null)
        {
            values["Master:Registry:BaseAddress"] = "http://127.0.0.1:1/";
            values["Master:Registry:LocalCopyDirectory"] = registryDirectory;
            values["Master:Registry:RequestTimeout"] = "00:00:01";
        }

        return new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
    }

    private IHost BuildNormalizerHost(SourceProfile profile)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Local" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Normalizer"] = _connectionString,
            ["Normalizer:StoragePath"] = _storage,
            ["Normalizer:CandidateTransport"] = "Memory",
        });
        builder.Services.AddNormalizer(builder.Configuration, builder.Environment.EnvironmentName);
        builder.Services.AddSingleton<IRegistryCollection<SourceProfile>>(new FixedSourceProfiles(profile));
        return builder.Build();
    }

    private async Task PrepareNormalizerAsync(IHost host)
    {
        await LandingSchema.ApplyAsync(_connectionString);
        var initializer = host.Services.GetServices<IHostedService>()
            .OfType<NormalizerDatabaseInitializer>()
            .Single();
        await initializer.StartAsync(CancellationToken.None);
        await new MasterTestBed(_connectionString).EnsureSchemaAsync();
    }

    private async Task StoreBatchAsync(string batchId, DateTimeOffset recordedAt, byte[] payload)
    {
        var stored = await new LocalDiskRawStorage(_storage).PutAsync(payload, CancellationToken.None);
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await new RawBatchStore(dataSource).SaveAsync(
            new RawBatch(batchId, KnownSources.Inoa, InoaFormats.Json, stored.Hash, stored.ObjectUri, stored.Size, recordedAt),
            CancellationToken.None);
    }

    private async Task<(long Count, DateTimeOffset? ObservedAt)> BatchClaimInfoAsync(string batchId)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*), min(observed_at) FROM claim WHERE batch_id = @batch_id",
            connection);
        command.Parameters.AddWithValue("batch_id", batchId);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1));
    }

    private async Task<int> CountAsync(Guid instrumentId, string table, string column)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"SELECT count(*) FROM {table} WHERE {column} = @id",
            connection);
        command.Parameters.AddWithValue("id", column == "subject" ? instrumentId.ToString() : instrumentId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static string Sample(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "samples", "inoa", fileName);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Amostra {fileName} não encontrada a partir de {AppContext.BaseDirectory}.");
    }

    public void Dispose()
    {
        if (Directory.Exists(_storage))
            Directory.Delete(_storage, recursive: true);
    }
}
