using InstrumentManager.Contracts;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Pipeline;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Normalizer;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Sources;
using InstrumentManager.Sources.Inoa;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using NpgsqlTypes;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class IngestionIdempotencyTests(PostgresFixture postgres) : IDisposable
{
    private const string Cetip = "CDBR260086U";
    private const string VendorId = "3b212808c38f4369823401a183dff1b6";
    private const string FileName = "cdb-cdbr260086u.json";

    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-idem-" + Guid.NewGuid().ToString("n"));

    [Fact]
    public async Task Same_file_three_times_does_not_duplicate_instruments_or_claims()
    {
        using var host = BuildHost();
        await PrepareAsync(host);

        var existed = await CountCetipAliasesAsync() > 0;
        var aliasesBefore = await AliasIdsAsync();
        string? batchId = null;

        try
        {
            var payload = await File.ReadAllBytesAsync(Sample(FileName));
            var hash = ContentHash.Sha256Hex(payload);
            batchId = PayloadDigest.BatchId(hash, FileName);
            var received = new EventEnvelope<RawReceived>(
                "evt-" + batchId,
                EventTypes.RawReceived,
                1,
                "inoa:" + batchId,
                DateTimeOffset.UtcNow,
                batchId,
                null,
                new RawReceived("inoa", batchId, InoaFormats.Json, hash, payload, null));

            var storage = host.Services.GetRequiredService<IRawStorage>();
            var dataSource = host.Services.GetRequiredService<NpgsqlDataSource>();
            var landing = new LandingProcessor(
                storage,
                new RawBatchStore(dataSource),
                new RawStoredChannel(),
                MapperRegistry.Discover(),
                TimeProvider.System);

            EventEnvelope<RawStored>? stored = null;
            for (var time = 0; time < 3; time++)
                stored = await landing.StoreAsync(received, CancellationToken.None);

            Assert.NotNull(stored);
            Assert.Equal(hash, stored.Data.Hash);
            Assert.Equal(1, await CountAsync("SELECT count(*) FROM raw_batches WHERE batch_id = @batch_id", ("batch_id", batchId)));
            Assert.Single(Directory.EnumerateFiles(_storagePath));

            var saved = await new RawBatchStore(dataSource).FindAsync(batchId, CancellationToken.None);
            Assert.NotNull(saved);
            var batch = new StoredBatch(
                saved.BatchId,
                saved.SourceId,
                saved.Format,
                saved.Hash,
                saved.ObjectUri,
                saved.Size,
                saved.RecordedAt);

            var processor = host.Services.GetRequiredService<CandidateProcessor>();
            var passes = new List<EventEnvelope<InstrumentCandidate>>();
            for (var time = 0; time < 3; time++)
            {
                var published = (await processor.HandleAsync(batch, CancellationToken.None)).Candidates;
                Assert.Single(published);
                passes.Add(published[0]);
            }

            Assert.Equal(passes[0].Data.InstrumentId, passes[1].Data.InstrumentId);
            Assert.Equal(passes[0].Data.InstrumentId, passes[2].Data.InstrumentId);
            Assert.Equal(ClaimSignature(passes[0]), ClaimSignature(passes[1]));
            Assert.Equal(ClaimSignature(passes[0]), ClaimSignature(passes[2]));
            Assert.Equal(passes[0].Data.Claims.Count, passes[0].Data.Claims.Select(claim => claim.Path).Distinct().Count());
            Assert.Equal(1, await CountCetipAliasesAsync());
            Assert.Equal(0, await DuplicateAliasGroupsAsync(Guid.Parse(passes[0].Data.InstrumentId!)));

            var pump = host.Services.GetRequiredService<NormalizerPump>();
            Assert.Equal(1, await pump.DrainAsync(CancellationToken.None));
            Assert.Equal(1, await CountCetipAliasesAsync());
            Assert.Equal(0, await pump.DrainAsync(CancellationToken.None));
        }
        finally
        {
            await CleanupAsync(batchId, aliasesBefore, existed);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
    }

    private IHost BuildHost()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Normalizer"] = postgres.ConnectionString,
            ["Normalizer:StoragePath"] = _storagePath,
        });
        builder.Services.AddNormalizer(builder.Configuration);
        return builder.Build();
    }

    private async Task PrepareAsync(IHost host)
    {
        await LandingSchema.ApplyAsync(postgres.ConnectionString);
        var initializer = host.Services.GetServices<IHostedService>().OfType<NormalizerDatabaseInitializer>().Single();
        await initializer.StartAsync(CancellationToken.None);

        await using var connection = await OpenAsync();
        await using (var processed = new NpgsqlCommand("DELETE FROM normalizer_processed", connection))
            await processed.ExecuteNonQueryAsync();
        await using var batches = new NpgsqlCommand("DELETE FROM raw_batches", connection);
        await batches.ExecuteNonQueryAsync();
    }

    private async Task CleanupAsync(string? batchId, Guid[] aliasesBefore, bool existed)
    {
        await using var connection = await OpenAsync();
        Guid? createdInstrument = null;
        if (!existed)
        {
            await using var lookup = new NpgsqlCommand(
                """
                SELECT instrument_id
                FROM instrument_aliases
                WHERE id_type = 'CETIP_CODE' AND id_value = @cetip AND valid_to IS NULL
                """,
                connection);
            lookup.Parameters.AddWithValue("cetip", Cetip);
            var scalar = await lookup.ExecuteScalarAsync();
            if (scalar is Guid instrumentId)
                createdInstrument = instrumentId;
        }

        await using (var aliases = new NpgsqlCommand(
            """
            DELETE FROM instrument_aliases
            WHERE NOT (alias_id = ANY(@ids))
              AND (
                (id_type = 'CETIP_CODE' AND id_value = @cetip)
                OR (id_type = 'TICKER' AND id_value = @cetip)
                OR (id_type = 'VENDOR_ID' AND id_value = @vendor))
            """,
            connection))
        {
            aliases.Parameters.Add(new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
            {
                Value = aliasesBefore,
            });
            aliases.Parameters.AddWithValue("cetip", Cetip);
            aliases.Parameters.AddWithValue("vendor", VendorId);
            await aliases.ExecuteNonQueryAsync();
        }

        if (createdInstrument is Guid created)
        {
            await using var instrument = new NpgsqlCommand(
                """
                DELETE FROM instrument
                WHERE instrument_id = @instrument_id
                  AND NOT EXISTS (
                    SELECT 1 FROM instrument_aliases WHERE instrument_id = @instrument_id)
                """,
                connection);
            instrument.Parameters.AddWithValue("instrument_id", created);
            await instrument.ExecuteNonQueryAsync();
        }

        if (batchId is null)
            return;

        await using (var batches = new NpgsqlCommand("DELETE FROM raw_batches WHERE batch_id = @batch_id", connection))
        {
            batches.Parameters.AddWithValue("batch_id", batchId);
            await batches.ExecuteNonQueryAsync();
        }

        await using var processed = new NpgsqlCommand(
            "DELETE FROM normalizer_processed WHERE batch_id = @batch_id",
            connection);
        processed.Parameters.AddWithValue("batch_id", batchId);
        await processed.ExecuteNonQueryAsync();
    }

    private static string[] ClaimSignature(EventEnvelope<InstrumentCandidate> candidate) =>
        candidate.Data.Claims
            .Select(claim => claim.Path + "=" + claim.Value.GetRawText())
            .Order(StringComparer.Ordinal)
            .ToArray();

    private async Task<long> CountCetipAliasesAsync() =>
        await CountAsync(
            """
            SELECT count(*)
            FROM instrument_aliases
            WHERE id_type = 'CETIP_CODE' AND id_value = @cetip AND valid_to IS NULL
            """,
            ("cetip", Cetip));

    private async Task<long> DuplicateAliasGroupsAsync(Guid instrumentId) =>
        await CountAsync(
            """
            SELECT count(*) FROM (
                SELECT id_type, id_value
                FROM instrument_aliases
                WHERE instrument_id = @instrument_id AND valid_to IS NULL
                GROUP BY id_type, id_value
                HAVING count(*) > 1) duplicates
            """,
            ("instrument_id", instrumentId));

    private async Task<Guid[]> AliasIdsAsync()
    {
        await using var connection = await OpenAsync();
        await using var command = new NpgsqlCommand("SELECT alias_id FROM instrument_aliases", connection);
        var ids = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            ids.Add(reader.GetGuid(0));
        return ids.ToArray();
    }

    private async Task<long> CountAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        return connection;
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
}
