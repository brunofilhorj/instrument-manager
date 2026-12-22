using System.Text;
using InstrumentManager.Contracts;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Pipeline;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Sources;
using InstrumentManager.Sources.Inoa;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class CadastralChangeTests(PostgresFixture postgres) : IDisposable
{
    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-cadastral-" + Guid.NewGuid().ToString("n"));

    [Fact]
    public async Task Same_payload_with_only_last_price_changed_is_not_a_cadastral_change()
    {
        await using var harness = await Harness.OpenAsync(postgres.ConnectionString, _storagePath);

        const string fileName = "equities-price.json";
        var first = await harness.StoreAsync(fileName, Payload(lastPrice: 10, description: "ENERGIAS BR"));
        var second = await harness.StoreAsync(fileName, Payload(lastPrice: 11, description: "ENERGIAS BR"));

        Assert.True(first.CadastralChange);
        Assert.NotNull(first.CadastralHash);
        Assert.Equal(first.CadastralHash, second.CadastralHash);
        Assert.False(second.CadastralChange);
        Assert.NotEqual(first.Hash, second.Hash);
    }

    [Fact]
    public async Task Different_description_is_a_cadastral_change()
    {
        await using var harness = await Harness.OpenAsync(postgres.ConnectionString, _storagePath);

        const string fileName = "equities-description.json";
        await harness.StoreAsync(fileName, Payload(lastPrice: 10, description: "ENERGIAS BR", symbol: "ENBR3D"));
        var changed = await harness.StoreAsync(fileName, Payload(lastPrice: 10, description: "ENERGIAS BR ON", symbol: "ENBR3D"));

        Assert.True(changed.CadastralChange);
    }

    [Fact]
    public async Task Batches_written_before_the_flag_stay_null()
    {
        await LandingSchema.ApplyAsync(postgres.ConnectionString);
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        var batchId = "legacy-" + Guid.NewGuid().ToString("n");
        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO raw_batches (
                batch_id, source_id, format, content_hash, object_uri, size_bytes, recorded_at)
            VALUES (@batch_id, 'inoa', 'inoa.json', @hash, 'file:///tmp/x', 1, now())
            """,
            connection))
        {
            insert.Parameters.AddWithValue("batch_id", batchId);
            insert.Parameters.AddWithValue("hash", new string('c', 64));
            await insert.ExecuteNonQueryAsync();
        }

        await using var dataSource = NpgsqlDataSource.Create(postgres.ConnectionString);
        var stored = await new RawBatchStore(dataSource).FindAsync(batchId, CancellationToken.None);

        Assert.NotNull(stored);
        Assert.Null(stored.CadastralHash);
        Assert.Null(stored.CadastralChange);
    }

    public void Dispose()
    {
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
    }

    private static byte[] Payload(int lastPrice, string description, string symbol = "ENBR3") =>
        Encoding.UTF8.GetBytes(
            $$"""
            {"symbol":"{{symbol}}","description":"{{description}}","lastPrice":{{lastPrice}}}
            """);

    private sealed class Harness : IAsyncDisposable
    {
        private readonly NpgsqlDataSource _dataSource;
        private readonly LandingProcessor _processor;
        private readonly RawBatchStore _store;
        private int _tick;

        private Harness(NpgsqlDataSource dataSource, LandingProcessor processor, RawBatchStore store)
        {
            _dataSource = dataSource;
            _processor = processor;
            _store = store;
        }

        public static async Task<Harness> OpenAsync(string connectionString, string storagePath)
        {
            await LandingSchema.ApplyAsync(connectionString);
            var dataSource = NpgsqlDataSource.Create(connectionString);
            var store = new RawBatchStore(dataSource);
            var processor = new LandingProcessor(
                new LocalDiskRawStorage(storagePath),
                store,
                new RawStoredChannel(),
                MapperRegistry.Discover(),
                TimeProvider.System);
            return new Harness(dataSource, processor, store);
        }

        public async Task<RawBatch> StoreAsync(string fileName, byte[] payload)
        {
            var hash = ContentHash.Sha256Hex(payload);
            var batchId = PayloadDigest.BatchId(hash, fileName);
            var received = new EventEnvelope<RawReceived>(
                "evt-" + batchId,
                EventTypes.RawReceived,
                1,
                "inoa:" + batchId,
                new DateTimeOffset(2026, 12, 20, 3, _tick++, 0, TimeSpan.Zero),
                batchId,
                null,
                new RawReceived("inoa", batchId, InoaFormats.Json, hash, payload, null));

            await _processor.StoreAsync(received, CancellationToken.None);
            return (await _store.FindAsync(batchId, CancellationToken.None))!;
        }

        public ValueTask DisposeAsync() => _dataSource.DisposeAsync();
    }
}
