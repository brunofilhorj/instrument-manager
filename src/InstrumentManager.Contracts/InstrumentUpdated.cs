namespace InstrumentManager.Contracts;

public sealed record InstrumentUpdated(
    string InstrumentId,
    long Version,
    DateTimeOffset RecordedAt,
    IReadOnlyList<FieldChange> Changes);
