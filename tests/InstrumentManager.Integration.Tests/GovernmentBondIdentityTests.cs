using System.Text;
using System.Text.Json.Nodes;
using InstrumentManager.Domain;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Normalizer;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Sources.Inoa;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Two NTN-B of the sample share the SELIC code 760199 and differ only in maturity. Each test has its own database,
/// because both orders use the same bonds.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class GovernmentBondIdentityTests(PostgresFixture postgres) : IDisposable
{
    private const string First = "NTN-B_760199@20261201";
    private const string Second = "NTN-B_760199@20261203";

    private readonly string _storagePath = Path.Combine(Path.GetTempPath(), "im-selic-" + Guid.NewGuid().ToString("n"));

    [Theory]
    [InlineData(First, Second)]
    [InlineData(Second, First)]
    public async Task Bonds_with_the_same_selic_code_become_two_instruments_and_resending_changes_nothing(
        string earlier, string later)
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        using var host = await StartAsync(connectionString);

        var earlierId = await SendAsync(host, Bond(earlier));
        var laterId = await SendAsync(host, Bond(later));

        Assert.NotEqual(earlierId, laterId);
        Assert.Equal(earlierId, await SendAsync(host, Resent(earlier)));
        Assert.Equal(laterId, await SendAsync(host, Resent(later)));
        Assert.Equal(2, await CountAsync(connectionString, "SELECT count(*) FROM instrument WHERE kind = 'GovernmentBond'"));
        Assert.Equal(2, await CountAsync(connectionString, "SELECT count(*) FROM instrument"));
        Assert.Equal(2, await CountAsync(connectionString, "SELECT count(*) FROM instrument_aliases WHERE id_type = 'SELIC_CODE'"));
        Assert.Equal(0, await CountAsync(connectionString, "SELECT count(*) FROM quarantine"));
    }

    [Fact]
    public async Task Selic_code_with_maturity_finds_the_bond_when_the_source_id_changes()
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        using var host = await StartAsync(connectionString);
        var firstId = await SendAsync(host, Bond(First));
        await SendAsync(host, Bond(Second));

        var changed = Bond(First);
        foreach (var field in new[] { "id", "isin", "securityID", "symbol" })
            changed[field] = null;

        Assert.Equal(firstId, await SendAsync(host, changed));
        Assert.Equal(2, await CountAsync(connectionString, "SELECT count(*) FROM instrument"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_storagePath))
            Directory.Delete(_storagePath, recursive: true);
    }

    private static JsonNode Bond(string symbol) =>
        JsonNode.Parse(File.ReadAllBytes(InoaSamples.PathOf("2026-12-24/debts.json")))!.AsArray()
            .Single(item => item!["symbol"]!.GetValue<string>() == symbol)!
            .DeepClone();

    // Same bond, other bytes: an identical payload would stop at the Landing.
    private static JsonNode Resent(string symbol)
    {
        var bond = Bond(symbol);
        bond["description"] = symbol + " (resent)";
        return bond;
    }

    private async Task<IHost> StartAsync(string connectionString)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Normalizer"] = connectionString,
            ["Normalizer:StoragePath"] = _storagePath,
            ["Normalizer:CandidateTransport"] = "Memory",
        });
        builder.Services.AddNormalizer(builder.Configuration);
        var host = builder.Build();
        await LandingSchema.ApplyAsync(connectionString);
        await host.Services.GetServices<IHostedService>().OfType<NormalizerDatabaseInitializer>().Single()
            .StartAsync(CancellationToken.None);
        return host;
    }

    /// <summary>Sends the item in a batch of its own and returns the instrument it resolved to.</summary>
    private static async Task<string> SendAsync(IHost host, JsonNode item)
    {
        var payload = Encoding.UTF8.GetBytes(new JsonArray(item).ToJsonString());
        var stored = await host.Services.GetRequiredService<IRawStorage>().PutAsync(payload, CancellationToken.None);
        var batch = new StoredBatch(
            Guid.NewGuid().ToString("n"),
            KnownSources.Inoa,
            InoaFormats.Json,
            stored.Hash,
            stored.ObjectUri,
            stored.Size,
            DateTimeOffset.UtcNow);

        var result = await host.Services.GetRequiredService<CandidateProcessor>().HandleAsync(batch, CancellationToken.None);

        var instrumentId = Assert.Single(result.Candidates).Data.InstrumentId;
        Assert.NotNull(instrumentId);
        return instrumentId;
    }

    private static async Task<long> CountAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}
