namespace InstrumentManager.Master.Metrics;

/// <summary>
/// Cobertura de um campo numa classe: instrumentos com valor vigente no caminho sobre o total da classe.
/// </summary>
public sealed record FieldCoverage(string Kind, string Path, long Covered, long Total)
{
    public double Ratio => Total == 0 ? 0 : (double)Covered / Total;
}
