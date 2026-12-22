using InstrumentManager.Sources;
using InstrumentManager.Contracts;
using InstrumentManager.Landing;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Pipeline;
using InstrumentManager.Landing.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class LandingHostTests(PostgresFixture postgres) : IDisposable
{
    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-landing-" + Guid.NewGuid().ToString("n"));

    [Fact]
    public async Task Raw_received_is_stored_once_and_raw_stored_is_emitted_before_ack()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Landing"] = postgres.ConnectionString,
            ["Landing:StoragePath"] = _storagePath,
        });
        builder.Services.AddLanding(builder.Configuration);

        using var host = builder.Build();
        await host.StartAsync();
        try
        {
            var inbox = host.Services.GetRequiredService<IRawReceivedInbox>();
            var bus = host.Services.GetRequiredService<RawStoredChannel>();
            var storage = host.Services.GetRequiredService<IRawStorage>();
            await using var reader = bus.ReadAllAsync(CancellationToken.None).GetAsyncEnumerator();

            var payload = "{\"symbol\":\"ENBR3\"}"u8.ToArray();
            var received = Received("batch-enbr3", payload, claimCheckUri: null);
            await inbox.PublishAsync(received, CancellationToken.None);
            Assert.True(await reader.MoveNextAsync());
            var stored = reader.Current;

            Assert.Equal(EventTypes.RawStored, stored.Type);
            Assert.Equal(1, stored.SchemaVersion);
            Assert.Equal("inoa:batch-enbr3", stored.Subject);
            Assert.Equal(received.EventId, stored.CausationId);
            Assert.Equal(received.CorrelationId, stored.CorrelationId);
            Assert.Equal(received.Data.Hash, stored.Data.Hash);
            Assert.Equal(payload.Length, stored.Data.Size);
            Assert.Equal(payload, (await storage.GetAsync(stored.Data.ObjectUri, CancellationToken.None)).ToArray());
            Assert.Equal([Path.Combine(_storagePath, stored.Data.Hash)], Directory.EnumerateFiles(_storagePath));

            await inbox.PublishAsync(received, CancellationToken.None);
            Assert.True(await reader.MoveNextAsync());
            Assert.NotEqual(stored.EventId, reader.Current.EventId);
            Assert.Equal(stored.Data, reader.Current.Data);
            Assert.Equal(1, await CountAsync("batch-enbr3"));

            var staged = Path.Combine(_storagePath, "staged.json");
            var stagedBytes = "{\"symbol\":\"CDB\"}"u8.ToArray();
            await File.WriteAllBytesAsync(staged, stagedBytes);
            var claim = Received("batch-cdb", stagedBytes, new Uri(staged).AbsoluteUri) with
            {
                Data = Received("batch-cdb", stagedBytes, new Uri(staged).AbsoluteUri).Data with { Payload = null },
            };
            await inbox.PublishAsync(claim, CancellationToken.None);
            Assert.True(await reader.MoveNextAsync());
            Assert.Equal(stagedBytes, (await storage.GetAsync(reader.Current.Data.ObjectUri, CancellationToken.None)).ToArray());
            Assert.Equal("batch-cdb", (await FindAsync("batch-cdb"))!.BatchId);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task Ack_waits_for_the_durable_write_and_the_stored_event()
    {
        var steps = new List<string>();
        var inbox = new RawReceivedInbox();
        var processor = new LandingProcessor(
            new StepStorage(steps),
            new StepBatches(steps),
            new StepPublisher(steps),
            MapperRegistry.Discover(),
            TimeProvider.System);
        var pump = new LandingPump(inbox, processor);
        using var stop = new CancellationTokenSource();
        var running = pump.RunAsync(stop.Token);

        var payload = "{\"ok\":true}"u8.ToArray();
        await inbox.PublishAsync(Received("batch-order", payload, claimCheckUri: null), CancellationToken.None);
        steps.Add("acked");
        Assert.Equal(["object", "batch", "emitted", "acked"], steps);

        var mismatch = Received("batch-bad", payload, claimCheckUri: null) with
        {
            Data = Received("batch-bad", payload, claimCheckUri: null).Data with { Hash = new string('b', 64) },
        };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            inbox.PublishAsync(mismatch, CancellationToken.None).AsTask());
        Assert.Contains("não confere", error.Message, StringComparison.Ordinal);
        Assert.Equal(["object", "batch", "emitted", "acked"], steps);

        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
    }

    public void Dispose()
    {
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
    }

    private static EventEnvelope<RawReceived> Received(string batchId, byte[] payload, string? claimCheckUri)
    {
        var hash = ContentHash.Sha256Hex(payload);
        return new EventEnvelope<RawReceived>(
            "evt-" + batchId,
            EventTypes.RawReceived,
            1,
            "inoa:" + batchId,
            new DateTimeOffset(2026, 12, 12, 3, 0, 0, TimeSpan.Zero),
            batchId,
            null,
            new RawReceived("inoa", batchId, "inoa.json.v1", hash, payload, claimCheckUri));
    }

    private async Task<int> CountAsync(string batchId)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM raw_batches WHERE batch_id = @batch_id",
            connection);
        command.Parameters.AddWithValue("batch_id", batchId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private async Task<RawBatch?> FindAsync(string batchId)
    {
        await using var dataSource = NpgsqlDataSource.Create(postgres.ConnectionString);
        return await new RawBatchStore(dataSource).FindAsync(batchId, CancellationToken.None);
    }

    private sealed class StepStorage(List<string> steps) : IRawStorage
    {
        public Task<RawObject> PutAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
        {
            steps.Add("object");
            var hash = ContentHash.Sha256Hex(content.Span);
            return Task.FromResult(new RawObject("file:///tmp/" + hash, hash, content.Length));
        }

        public Task<ReadOnlyMemory<byte>> GetAsync(string objectUri, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task DeleteAsync(string objectUri, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class StepBatches(List<string> steps) : IRawBatchStore
    {
        public Task<RawBatch> SaveAsync(RawBatch batch, CancellationToken cancellationToken)
        {
            steps.Add("batch");
            return Task.FromResult(batch);
        }

        public Task<RawBatch?> FindAsync(string batchId, CancellationToken cancellationToken) =>
            Task.FromResult<RawBatch?>(null);

        public Task<string?> FindLatestCadastralHashAsync(
            string sourceId,
            string batchKey,
            string excludeBatchId,
            CancellationToken cancellationToken) =>
            Task.FromResult<string?>(null);

        public Task<IReadOnlyList<RawBatch>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RawBatch>>([]);

        public Task DeleteAsync(string batchId, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<int> CountByHashAsync(string contentHash, CancellationToken cancellationToken) =>
            Task.FromResult(0);
    }

    private sealed class StepPublisher(List<string> steps) : IRawStoredPublisher
    {
        public Task PublishAsync(EventEnvelope<RawStored> stored, CancellationToken cancellationToken)
        {
            steps.Add("emitted");
            return Task.CompletedTask;
        }
    }
}
