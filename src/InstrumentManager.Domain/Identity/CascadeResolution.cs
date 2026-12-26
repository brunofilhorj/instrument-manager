namespace InstrumentManager.Domain;

/// <param name="CanBeNew">
/// No conflito, nenhum identificador da linha pertence a outro instrumento: ela pode ser um instrumento novo.
/// </param>
public sealed record CascadeResolution(
    Guid? InstrumentId,
    IReadOnlyList<Guid> InstrumentIds,
    string? Reason,
    bool CanBeNew = false)
{
    public bool IsMatch => InstrumentId is not null;

    public bool IsConflict => Reason is not null;

    public bool IsNone => InstrumentId is null && Reason is null;

    public static CascadeResolution Match(Guid instrumentId) => new(instrumentId, [instrumentId], null);

    public static CascadeResolution Conflict(IReadOnlyList<Guid> instrumentIds, string reason, bool canBeNew = false) =>
        new(null, instrumentIds, reason, canBeNew);

    public static CascadeResolution None() => new(null, [], null);
}
