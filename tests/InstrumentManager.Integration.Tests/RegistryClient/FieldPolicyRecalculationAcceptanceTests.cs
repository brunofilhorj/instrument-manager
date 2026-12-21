using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Integration.Tests.Registry;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Master;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Normalizer.Persistence;
using InstrumentManager.Registry.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace InstrumentManager.Integration.Tests.RegistryClient;

/// <summary>
/// T-15 da Fase 1, critério 3.6: rebaixar a prioridade de uma fonte no Admin.Api, aprovar por outra pessoa e
/// ativar recalcula o cadastro no Master a partir dos claims gravados, e só onde o vencedor mudou sai
/// <c>instrument.updated</c>. O <c>policy.changed</c> gravado pelo Admin.Api chega ao handler do Registry.Client
/// do Master como chegaria pelo <c>im.admin.v1</c>.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class FieldPolicyRecalculationAcceptanceTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Alpha = "alpha";
    private const string Beta = "beta";
    private const string FieldPolicyItem = "/registry/items/FieldPolicySet/default";

    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 14, 15, 0, 0, TimeSpan.Zero);

    private readonly TemporaryDirectory _localCopies = new();
    private string _connectionString = string.Empty;
    private string _adminConnectionString = string.Empty;
    private AdminApiFactory _api = null!;
    private HttpClient _client = null!;
    private HttpClient _approver = null!;

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.CreateIsolatedDatabaseAsync();
        _adminConnectionString = await postgres.CreateIsolatedDatabaseAsync();
        _api = new AdminApiFactory(_adminConnectionString);
        _client = _api.CreateClient();
        _approver = _api.CreateApproverClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        _approver.Dispose();
        await _api.DisposeAsync();
        _localCopies.Dispose();
    }

    [Fact]
    public async Task Demoting_a_source_publishes_updated_only_where_the_winner_changed()
    {
        using var master = await StartMasterAsync();
        var recalculator = master.Services.GetRequiredService<FieldPolicyRecalculator>();
        await ActivateSourceOrderAsync(master, Alpha, Beta, KnownSources.Inoa);
        await recalculator.RunAsync(CancellationToken.None);
        var bed = new MasterTestBed(_connectionString, master.Services.GetRequiredService<IRegistryConfig<FieldPolicySet>>());
        var diverging = await InstrumentWithNamesAsync(bed, "DVRG3", "Alpha name", "Beta name");
        var agreeing = await InstrumentWithNamesAsync(bed, "AGRE3", "Same name", "Same name");

        var demotion = await ActivateSourceOrderAsync(master, Beta, Alpha, KnownSources.Inoa);
        var result = await recalculator.RunAsync(CancellationToken.None);

        var updated = await UpdatedByPolicyAsync(demotion);
        Assert.Equal(new FieldPolicyRecalculationResult(Recalculated: 2, Published: 1), result);
        Assert.Equal([diverging], updated);
        Assert.DoesNotContain(agreeing, updated);
        Assert.Equal(FieldPolicyRecalculationResult.None, await recalculator.RunAsync(CancellationToken.None));
    }

    /// <summary>Master com o Registry no Admin.Api em memória, schema aplicado e a política carregada (versão 1).</summary>
    private async Task<IHost> StartMasterAsync()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Master"] = _connectionString,
            ["Master:StoragePath"] = _localCopies.Path,
            [$"{MasterServiceCollectionExtensions.RegistrySection}:BaseAddress"] = "http://admin-api.test/",
            [$"{MasterServiceCollectionExtensions.RegistrySection}:LocalCopyDirectory"] = _localCopies.Path,
        });
        builder.Services.AddSingleton(new RegistryApiClient(_api.CreateClient()));
        builder.Services.AddMaster(builder.Configuration);
        var host = builder.Build();

        await LandingSchema.ApplyAsync(_connectionString);
        await IdentitySchema.ApplyAsync(_connectionString);
        await NormalizerSchema.ApplyAsync(_connectionString);
        await host.Services.GetServices<IHostedService>().OfType<MasterDatabaseInitializer>().Single().StartAsync(CancellationToken.None);
        await host.Services.GetRequiredService<RegistryConfigCatalog>().LoadAllAsync(CancellationToken.None);
        return host;
    }

    /// <summary>
    /// Alice propõe a semente com a ordem de fontes informada, Bob aprova, e o <c>policy.changed</c> da ativação
    /// é entregue ao Master. Devolve o número da versão ativada.
    /// </summary>
    private async Task<int> ActivateSourceOrderAsync(IHost master, params string[] sourceOrder)
    {
        var content = JsonSerializer.SerializeToElement(RegistryConfigs.SeedWithSourceOrder(sourceOrder), RegistryContent.Options);
        var draft = await PostAsync($"{FieldPolicyItem}/versions", new { content, reason = "Prioridade das fontes." }, HttpStatusCode.Created);
        var versionId = draft.GetProperty("versionId").GetGuid();
        await PostAsync($"/registry/versions/{versionId}/submit", new { }, HttpStatusCode.OK);
        var active = await PostAsync(_approver, $"/registry/versions/{versionId}/approve", new { reason = "Ok." }, HttpStatusCode.OK);
        Assert.Equal("Active", active.GetProperty("status").GetString());

        await DeliverLatestPolicyChangedAsync(master);
        var version = master.Services.GetRequiredService<IRegistryConfig<FieldPolicySet>>().Version;
        return version ?? throw new InvalidOperationException("A política ativada não chegou ao Master.");
    }

    private async Task DeliverLatestPolicyChangedAsync(IHost master)
    {
        await using var dataSource = NpgsqlDataSource.Create(_adminConnectionString);
        await using var command = dataSource.CreateCommand(
            """
            SELECT event_id, subject, occurred_at, payload::text
            FROM admin_outbox
            WHERE type = @type
            ORDER BY occurred_at DESC, event_id DESC
            LIMIT 1
            """);
        command.Parameters.AddWithValue("type", EventTypes.PolicyChanged);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        using var payload = JsonDocument.Parse(reader.GetString(3));
        var envelope = new EventEnvelope<object>(
            reader.GetString(0),
            EventTypes.PolicyChanged,
            1,
            reader.GetString(1),
            reader.GetFieldValue<DateTimeOffset>(2),
            null,
            null,
            payload.RootElement.Clone());

        var handler = new RegistryEventHandler(master.Services.GetRequiredService<RegistryConfigCatalog>());
        await handler.HandleAsync(envelope, CancellationToken.None);
    }

    private static async Task<Guid> InstrumentWithNamesAsync(MasterTestBed bed, string ticker, string alphaName, string betaName)
    {
        var instrumentId = await bed.NewInstrumentAsync(InstrumentKind.Equity, alphaName, (IdentifierType.TICKER, ticker));
        await bed.ApplyAsync(instrumentId, ObservedAt, Alpha, MasterTestBed.Claims(("name", alphaName)));
        await bed.ApplyAsync(instrumentId, ObservedAt, Beta, MasterTestBed.Claims(("name", betaName)));
        return instrumentId;
    }

    private async Task<IReadOnlyList<Guid>> UpdatedByPolicyAsync(int version)
    {
        await using var dataSource = NpgsqlDataSource.Create(_connectionString);
        await using var command = dataSource.CreateCommand(
            "SELECT subject FROM outbox WHERE type = @type AND causation_id = @causation_id");
        command.Parameters.AddWithValue("type", EventTypes.InstrumentUpdated);
        command.Parameters.AddWithValue("causation_id", OutboxCause.ForFieldPolicy(version).CausationId);
        var subjects = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            subjects.Add(Guid.Parse(reader.GetString(0)));

        return subjects;
    }

    private Task<JsonElement> PostAsync(string path, object body, HttpStatusCode expected) =>
        PostAsync(_client, path, body, expected);

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object body, HttpStatusCode expected)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{path}: {(int)response.StatusCode} {text}");
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
