namespace InstrumentManager.Contracts;

public sealed record InstrumentStatusChanged(
    string InstrumentId,
    string From,
    string To,
    DateOnly ValidFrom);
