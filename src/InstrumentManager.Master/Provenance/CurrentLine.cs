namespace InstrumentManager.Master.Provenance;

/// <summary>The line of a source that feeds the record (<c>instrument_current_line</c>).</summary>
public sealed record CurrentLine(string SourceSystem, string LineId, DateOnly? ReportedOn, DateOnly? TradingStart);
