namespace InstrumentManager.Master.Provenance;

/// <summary>An identifier and the period it is valid for. Without <paramref name="ValidTo"/>, it still is.</summary>
public sealed record AliasPeriod(
    string IdType,
    string IdValue,
    string SourceSystem,
    DateOnly? ValidFrom,
    DateOnly? ValidTo);
