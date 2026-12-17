using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Master.Pipeline;
using InstrumentManager.Master.ReadModel;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// T-15 da Fase 1: o recálculo por política a partir dos claims gravados, retomável pelo cursor, só com a versão
/// em uso e sem nada a fazer quando o Registry está desligado.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class FieldPolicyRecalculatorTests(PostgresFixture postgres) : IAsyncLifetime
{
    private const string Alpha = "alpha";
    private const string Beta = "beta";

    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 14, 15, 0, 0, TimeSpan.Zero);
    private static readonly FieldPolicySet AlphaFirst = RegistryConfigs.SeedWithSourceOrder(Alpha, Beta, KnownSources.Inoa);
    private static readonly FieldPolicySet BetaFirst = RegistryConfigs.SeedWithSourceOrder(Beta, Alpha, KnownSources.Inoa);

    private readonly AdjustableRegistryConfig<FieldPolicySet> _policy = new(AlphaFirst, version: 1);
    private string _connectionString = string.Empty;
    private MasterTestBed _bed = null!;
    private NpgsqlDataSource _dataSource = null!;

    public async Task InitializeAsync()
    {
        _connectionString = await postgres.CreateIsolatedDatabaseAsync();
        _dataSource = NpgsqlDataSource.Create(_connectionString);
        _bed = new MasterTestBed(_connectionString, _policy);
        await _bed.EnsureSchemaAsync();
    }

    public async Task DisposeAsync() => await _dataSource.DisposeAsync();

    [Fact]
    public async Task Demoted_source_changes_only_the_instruments_where_the_sources_disagree()
    {
        await RecalculatorFor().RunAsync(CancellationToken.None);
        var diverging = await InstrumentWithNamesAsync("DVRG3", "Alpha name", "Beta name");
        var agreeing = await InstrumentWithNamesAsync("AGRE3", "Same name", "Same name");

        _policy.Activate(BetaFirst, version: 2);
        var result = await RecalculatorFor().RunAsync(CancellationToken.None);

        Assert.Equal(new FieldPolicyRecalculationResult(Recalculated: 2, Published: 1), result);
        Assert.Equal([diverging], await UpdatedByPolicyAsync(version: 2));
        Assert.Equal("\"Beta name\"", await OpenNameAsync(diverging));
        Assert.Equal("\"Same name\"", await OpenNameAsync(agreeing));
    }

    [Fact]
    public async Task Recalculation_resumes_after_the_last_recorded_instrument()
    {
        await RecalculatorFor().RunAsync(CancellationToken.None);
        var first = await InstrumentWithNamesAsync("FRST3", "Alpha first", "Beta first");
        var second = await InstrumentWithNamesAsync("SCND3", "Alpha second", "Beta second");
        var store = Store();
        _policy.Activate(BetaFirst, version: 2);
        await store.RequestAsync(2, BetaFirst, CancellationToken.None);
        await store.AdvanceAsync(2, first, CancellationToken.None);

        var result = await RecalculatorFor().RunAsync(CancellationToken.None);

        Assert.Equal(new FieldPolicyRecalculationResult(Recalculated: 1, Published: 1), result);
        Assert.Equal([second], await UpdatedByPolicyAsync(version: 2));
    }

    [Fact]
    public async Task Newer_version_supersedes_the_running_recalculation()
    {
        await RecalculatorFor().RunAsync(CancellationToken.None);
        var diverging = await InstrumentWithNamesAsync("SPRS3", "Alpha name", "Beta name");
        await Store().RequestAsync(2, BetaFirst, CancellationToken.None);

        _policy.Activate(BetaFirst, version: 3);
        await RecalculatorFor().RunAsync(CancellationToken.None);

        Assert.Equal(
            [(1, "Completed"), (2, "Superseded"), (3, "Completed")],
            await RecalculationStatusesAsync());
        Assert.Equal([diverging], await UpdatedByPolicyAsync(version: 3));
    }

    [Fact]
    public async Task Repeated_run_after_completion_recalculates_nothing()
    {
        await InstrumentWithNamesAsync("RPTD3", "Alpha name", "Beta name");
        _policy.Activate(BetaFirst, version: 2);
        await RecalculatorFor().RunAsync(CancellationToken.None);

        var again = await RecalculatorFor().RunAsync(CancellationToken.None);

        Assert.Equal(FieldPolicyRecalculationResult.None, again);
    }

    [Fact]
    public async Task Without_a_registry_version_nothing_is_recalculated()
    {
        await InstrumentWithNamesAsync("CODE3", "Alpha name", "Beta name");
        var codeDefault = new AdjustableRegistryConfig<FieldPolicySet>(RegistryDefaults.FieldPolicySet, version: null);

        var result = await RecalculatorFor(codeDefault).RunAsync(CancellationToken.None);

        Assert.Equal(FieldPolicyRecalculationResult.None, result);
        Assert.Empty(await RecalculationStatusesAsync());
    }

    /// <summary>Instrumento com o nome dito por cada fonte sintética, aplicado com a política em uso.</summary>
    private async Task<Guid> InstrumentWithNamesAsync(string ticker, string alphaName, string betaName)
    {
        var instrumentId = await _bed.NewInstrumentAsync(InstrumentKind.Equity, alphaName, (IdentifierType.TICKER, ticker));
        await _bed.ApplyAsync(instrumentId, ObservedAt, Alpha, MasterTestBed.Claims(("name", alphaName)));
        await _bed.ApplyAsync(instrumentId, ObservedAt, Beta, MasterTestBed.Claims(("name", betaName)));
        return instrumentId;
    }

    private FieldPolicyRecalculator RecalculatorFor(AdjustableRegistryConfig<FieldPolicySet>? policy = null)
    {
        var time = new FixedTime(ObservedAt.AddDays(1));
        var applier = new CandidateApplier(
            _dataSource,
            new SurvivorshipEngine(),
            policy ?? _policy,
            new InstrumentReadProjector(),
            new InstrumentStateReader(),
            time);
        return new FieldPolicyRecalculator(policy ?? _policy, Store(), applier, NullLogger<FieldPolicyRecalculator>.Instance);
    }

    private FieldPolicyRecalculationStore Store() => new(_dataSource, new FixedTime(ObservedAt.AddDays(1)));

    private async Task<IReadOnlyList<Guid>> UpdatedByPolicyAsync(int version)
    {
        await using var command = _dataSource.CreateCommand(
            "SELECT subject FROM outbox WHERE type = @type AND causation_id = @causation_id ORDER BY subject");
        command.Parameters.AddWithValue("type", EventTypes.InstrumentUpdated);
        command.Parameters.AddWithValue("causation_id", OutboxCause.ForFieldPolicy(version).CausationId);
        var subjects = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            subjects.Add(Guid.Parse(reader.GetString(0)));

        return subjects;
    }

    private async Task<string?> OpenNameAsync(Guid instrumentId)
    {
        await using var command = _dataSource.CreateCommand(
            "SELECT value::text FROM resolved_field WHERE instrument_id = @instrument_id AND path = 'name' AND valid_to IS NULL");
        command.Parameters.AddWithValue("instrument_id", instrumentId);
        return await command.ExecuteScalarAsync() as string;
    }

    private async Task<IReadOnlyList<(int Version, string Status)>> RecalculationStatusesAsync()
    {
        await using var command = _dataSource.CreateCommand(
            "SELECT policy_version, status FROM field_policy_recalculation ORDER BY policy_version");
        var statuses = new List<(int, string)>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            statuses.Add((reader.GetInt32(0), reader.GetString(1)));

        return statuses;
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
