namespace InstrumentManager.Master.Provenance;

/// <summary>Another instrument of the same paper.</summary>
/// <param name="Tickers">Tickers valid today.</param>
public sealed record RelatedInstrument(
    Guid InstrumentId,
    string Name,
    string Status,
    string? Segment,
    string? Market,
    IReadOnlyList<string> Tickers);
