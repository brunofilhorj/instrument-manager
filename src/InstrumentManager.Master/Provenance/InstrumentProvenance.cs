namespace InstrumentManager.Master.Provenance;

/// <summary>
/// Where each value of an instrument came from: its paper, identifiers, resolved history and the claims behind it.
/// </summary>
/// <param name="Security">The paper (ISIN). Null when the instrument has none, as in most of fixed income.</param>
/// <param name="Aliases">Every identifier, including the ones no longer valid.</param>
/// <param name="CurrentLines">The line of each source that feeds the record, when the source sends more than one.</param>
/// <param name="Fields">One entry per path, in path order.</param>
public sealed record InstrumentProvenance(
    Guid InstrumentId,
    string Name,
    string? Segment,
    string? Market,
    SecurityReference? Security,
    IReadOnlyList<AliasPeriod> Aliases,
    IReadOnlyList<CurrentLine> CurrentLines,
    IReadOnlyList<FieldProvenance> Fields);
