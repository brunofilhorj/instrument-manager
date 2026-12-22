using System.Diagnostics.Metrics;
using Npgsql;

namespace InstrumentManager.Master.Metrics;

/// <summary>
/// Cobertura de campos por classe (requisito 9.2) como a métrica <c>master.fields.coverage</c> (razão de 0 a 1,
/// com a classe e o caminho como atributos). A contagem vem do <c>resolved_field</c> vigente e só entra caminho que
/// algum instrumento da classe já tem. O <see cref="FieldCoverageWorker"/> renova de tempos em tempos; a coleta
/// do OpenTelemetry lê a última medida.
/// </summary>
public sealed class FieldCoverageMetrics : IDisposable
{
    public const string MeterName = "InstrumentManager.Master";

    private readonly NpgsqlDataSource _dataSource;
    private readonly Meter _meter = new(MeterName);
    private IReadOnlyList<FieldCoverage> _latest = [];

    public FieldCoverageMetrics(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
        _meter.CreateObservableGauge(
            "master.fields.coverage",
            Observe,
            unit: "1",
            description: "Share of instruments of a kind with a current value in the field.");
    }

    public IReadOnlyList<FieldCoverage> Latest => Volatile.Read(ref _latest);

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            WITH totals AS (
                SELECT kind, COUNT(*) AS total
                FROM instrument
                GROUP BY kind)
            SELECT i.kind, f.path, COUNT(*) AS covered, t.total
            FROM resolved_field f
            JOIN instrument i ON i.instrument_id = f.instrument_id
            JOIN totals t ON t.kind = i.kind
            WHERE f.valid_to IS NULL
            GROUP BY i.kind, f.path, t.total
            ORDER BY i.kind, f.path
            """,
            connection);
        var coverage = new List<FieldCoverage>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            coverage.Add(new FieldCoverage(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3)));

        Volatile.Write(ref _latest, coverage);
    }

    public void Dispose() => _meter.Dispose();

    private IEnumerable<Measurement<double>> Observe() =>
        Latest.Select(field => new Measurement<double>(
            field.Ratio,
            new KeyValuePair<string, object?>("instrument.kind", field.Kind),
            new KeyValuePair<string, object?>("field.path", field.Path)));
}
