using System.Net;
using InstrumentManager.Landing;
using InstrumentManager.Landing.Intake;
using InstrumentManager.Master;
using InstrumentManager.Normalizer;
using InstrumentManager.Sources.Inoa;
using InstrumentManager.Sources.Nelogica;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Entrada por diretório no host do Landing e o caminho local inteiro com os hosts rodando de verdade:
/// um payload copiado para o diretório vira instrumento consultável, sem nenhuma drenagem manual.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DirectoryIntakeTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string CdbSample = "cdb-cdbr260086u.json";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "im-intake-" + Guid.NewGuid().ToString("n"));
    private readonly List<IHost> _hosts = [];
    private string _connectionString = string.Empty;

    private string InputDirectory => Path.Combine(_root, "inbox");

    private string StoragePath => Path.Combine(_root, "raw");

    public async Task InitializeAsync() => _connectionString = await postgres.CreateIsolatedDatabaseAsync();

    public async Task DisposeAsync()
    {
        foreach (var host in _hosts)
        {
            await host.StopAsync();
            host.Dispose();
        }

        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Landing_WithoutInputDirectory_DoesNotReadAnyDirectory()
    {
        using var host = Build(Host.CreateApplicationBuilder(), LandingSettings(inputDirectory: null), AddLanding);

        Assert.Empty(host.Services.GetServices<IHostedService>().OfType<DirectoryIntakeWorker>());
    }

    [Theory]
    [InlineData("/tmp/in", null, "Landing:Sources:nova:Format is required.")]
    [InlineData(null, InoaFormats.Json, "Landing:Sources:nova:Directory is required.")]
    [InlineData("/tmp/in", "nova.v1", "'nova.v1' has no mapper")]
    public void Landing_WithAnInvalidSource_DoesNotStart(string? directory, string? format, string expected)
    {
        var settings = LandingSettings(inputDirectory: null);
        settings["Landing:Sources:nova:Directory"] = directory;
        settings["Landing:Sources:nova:Format"] = format;

        var error = Assert.Throws<InvalidOperationException>(() =>
            Build(Host.CreateApplicationBuilder(), settings, AddLanding));

        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public async Task FileDroppedInTheInputDirectory_IsStoredInTheLanding()
    {
        await StartAsync(LandingSettings(InputDirectory), AddLanding);

        DropSample(CdbSample);

        await WaitUntilAsync(async () => await CountAsync("SELECT count(*) FROM raw_batches") == 1);
        Assert.Equal(1, await CountAsync(
            "SELECT count(*) FROM raw_batches WHERE source_id = 'inoa' AND batch_id LIKE @suffix",
            ("suffix", "%:" + CdbSample)));
    }

    [Fact]
    public async Task Source_directories_store_payloads_with_their_own_source_and_format()
    {
        var settings = LandingSettings(inputDirectory: null);
        settings["Landing:Sources:inoa:Directory"] = Path.Combine(_root, "inbox", "inoa");
        settings["Landing:Sources:nelogica:Directory"] = Path.Combine(_root, "inbox", "nelogica");
        settings["Landing:Sources:inoa:Format"] = InoaFormats.Json;
        settings["Landing:Sources:nelogica:Format"] = NelogicaFormats.Json;
        await StartAsync(settings, AddLanding);

        Directory.CreateDirectory(settings["Landing:Sources:inoa:Directory"]!);
        Directory.CreateDirectory(settings["Landing:Sources:nelogica:Directory"]!);
        File.Copy(
            InoaSamples.PathOf(CdbSample),
            Path.Combine(settings["Landing:Sources:inoa:Directory"]!, CdbSample));
        File.Copy(
            FixturePath("enbr3f.json"),
            Path.Combine(settings["Landing:Sources:nelogica:Directory"]!, "enbr3f.json"));

        await WaitUntilAsync(async () => await CountAsync("SELECT count(*) FROM raw_batches") == 2);
        Assert.Equal(1, await CountAsync(
            "SELECT count(*) FROM raw_batches WHERE source_id = 'inoa' AND format = @format",
            ("format", InoaFormats.Json)));
        Assert.Equal(1, await CountAsync(
            "SELECT count(*) FROM raw_batches WHERE source_id = 'nelogica' AND format = @format",
            ("format", NelogicaFormats.Json)));
    }

    [Fact]
    public async Task DroppedCdb_BecomesQueryableWithAllHostsRunning()
    {
        // Em sequência, para que cada host termine de migrar o schema antes do próximo subir.
        await StartAsync(LandingSettings(InputDirectory), AddLanding);
        await StartAsync(NormalizerSettings(), AddNormalizer);
        await StartAsync(MasterSettings(), AddMaster);
        using var api = new QueryApiFactory(_connectionString);
        var client = api.CreateClient();

        DropSample(CdbSample);

        await WaitUntilAsync(async () =>
        {
            using var response = await client.GetAsync("/instruments/by-alias?idType=CETIP_CODE&idValue=CDBR260086U");
            return response.StatusCode == HttpStatusCode.OK;
        });
    }

    private Dictionary<string, string?> LandingSettings(string? inputDirectory)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Landing"] = _connectionString,
            ["Landing:StoragePath"] = StoragePath,
        };
        if (inputDirectory is not null)
        {
            settings["Landing:Sources:inoa:Directory"] = inputDirectory;
            settings["Landing:Sources:inoa:Format"] = InoaFormats.Json;
        }

        return settings;
    }

    private Dictionary<string, string?> NormalizerSettings() =>
        new()
        {
            ["ConnectionStrings:Normalizer"] = _connectionString,
            ["Normalizer:StoragePath"] = StoragePath,
        };

    private Dictionary<string, string?> MasterSettings() =>
        new()
        {
            ["ConnectionStrings:Master"] = _connectionString,
            ["Master:StoragePath"] = StoragePath,
        };

    private static void AddLanding(HostApplicationBuilder builder) => builder.Services.AddLanding(builder.Configuration);

    private static void AddNormalizer(HostApplicationBuilder builder) => builder.Services.AddNormalizer(builder.Configuration);

    private static void AddMaster(HostApplicationBuilder builder) => builder.Services.AddMaster(builder.Configuration);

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

    private async Task StartAsync(Dictionary<string, string?> settings, Action<HostApplicationBuilder> addHost)
    {
        var host = Build(Host.CreateApplicationBuilder(), settings, addHost);
        _hosts.Add(host);
        await host.StartAsync();
    }

    private static IHost Build(
        HostApplicationBuilder builder,
        Dictionary<string, string?> settings,
        Action<HostApplicationBuilder> addHost)
    {
        builder.Configuration.AddInMemoryCollection(settings);
        addHost(builder);
        return builder.Build();
    }

    private void DropSample(string fileName)
    {
        Directory.CreateDirectory(InputDirectory);
        File.Copy(InoaSamples.PathOf(fileName), Path.Combine(InputDirectory, fileName));
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTimeOffset.UtcNow + Timeout;
        while (!await condition())
        {
            if (DateTimeOffset.UtcNow > deadline)
                throw new TimeoutException($"A condição não foi atendida em {Timeout.TotalSeconds} s.");

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }
    }

    private async Task<long> CountAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
