using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Master;
using InstrumentManager.Sources.Inoa;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

[Collection(PostgresCollection.Name)]
public sealed class ReprojectCommandTests(PostgresFixture postgres) : IDisposable
{
    private readonly string _storage = Path.Combine(Path.GetTempPath(), "im-reproject-" + Guid.NewGuid().ToString("n"));

    [Fact]
    public void Help_documents_idempotent_replay_from_landing()
    {
        Assert.Contains("idempotente", ReprojectCommand.Help, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--batch", ReprojectCommand.Help, StringComparison.Ordinal);
        Assert.Contains("--instrument", ReprojectCommand.Help, StringComparison.Ordinal);
        Assert.Contains("Landing", ReprojectCommand.Help, StringComparison.Ordinal);
        Assert.Contains("Não cria claim", ReprojectCommand.Help, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Replaying_the_cdb_batch_does_not_add_resolved_fields_or_events()
    {
        await LandingSchema.ApplyAsync(postgres.ConnectionString);
        var bytes = await File.ReadAllBytesAsync(Sample("cdb-cdbr260086u.json"));
        var storage = new LocalDiskRawStorage(_storage);
        var stored = await storage.PutAsync(bytes, CancellationToken.None);
        var recordedAt = new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);
        const string batchId = "batch-reproject-cdbr260086u";
        await using var dataSource = NpgsqlDataSource.Create(postgres.ConnectionString);
        await new RawBatchStore(dataSource).SaveAsync(
            new RawBatch(batchId, "inoa", InoaFormats.Json, stored.Hash, stored.ObjectUri, stored.Size, recordedAt),
            CancellationToken.None);

        var configuration = Configuration();
        var reprojector = ReprojectCommand.Create(
            configuration,
            await ReprojectCommand.LoadFieldPolicyAsync(configuration, CancellationToken.None));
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

    private IConfiguration Configuration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Master"] = postgres.ConnectionString,
                ["Master:StoragePath"] = _storage,
            })
            .Build();

    private async Task<int> CountAsync(Guid instrumentId, string table, string column)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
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
