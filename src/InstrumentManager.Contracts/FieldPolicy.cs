namespace InstrumentManager.Contracts;

public sealed record FieldPolicy(
    string Path,
    Criticality Criticality,
    IReadOnlyList<string> SourceOrder,
    TimeSpan? MaxAge,
    double MinConfidence,
    decimal? Tolerance,
    SurvivorshipStrategy Strategy,
    Mutability Mutability);
