using InstrumentManager.Domain;
using InstrumentManager.Master.Metrics;
using Npgsql;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// T-30 (requisito 9.2): cobertura de campos por classe, a partir do valor vigente de cada instrumento.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class FieldCoverageMetricsTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 21, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Coverage_is_the_share_of_instruments_of_the_kind_with_a_current_value()
    {
        var connectionString = await postgres.CreateIsolatedDatabaseAsync();
        var master = new MasterTestBed(connectionString);
        var full = await master.NewInstrumentAsync(InstrumentKind.Equity, "COVR3", (IdentifierType.TICKER, "COVR3"));
        var partial = await master.NewInstrumentAsync(InstrumentKind.Equity, "COVR4", (IdentifierType.TICKER, "COVR4"));
        await master.ApplyAsync(full, ObservedAt, MasterTestBed.Inoa, MasterTestBed.Claims(("name", "Full"), ("equity.lotSize", 100m)));
        await master.ApplyAsync(partial, ObservedAt, MasterTestBed.Inoa, MasterTestBed.Claims(("name", "Partial")));
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        using var metrics = new FieldCoverageMetrics(dataSource);

        await metrics.RefreshAsync(CancellationToken.None);

        var equity = metrics.Latest.Where(field => field.Kind == nameof(InstrumentKind.Equity)).ToDictionary(field => field.Path);
        Assert.Equal(1.0, equity["name"].Ratio);
        Assert.Equal(0.5, equity["equity.lotSize"].Ratio);
        Assert.Equal(2, equity["equity.lotSize"].Total);
    }
}
