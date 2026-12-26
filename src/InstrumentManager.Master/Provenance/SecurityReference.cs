namespace InstrumentManager.Master.Provenance;

/// <summary>The paper of an instrument and the other instruments that trade it (ENBR3 and ENBR3F).</summary>
public sealed record SecurityReference(
    Guid SecurityId,
    string? Isin,
    string? ShareClass,
    IReadOnlyList<RelatedInstrument> OtherInstruments);
