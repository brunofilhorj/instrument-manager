namespace InstrumentManager.Domain;

public sealed record CascadeResolution(Guid? InstrumentId, IReadOnlyList<Guid> InstrumentIds, string? Reason)
{
    public bool IsMatch => InstrumentId is not null;

    public bool IsConflict => Reason is not null;

    public bool IsNone => InstrumentId is null && Reason is null;

    public static CascadeResolution Match(Guid instrumentId) => new(instrumentId, [instrumentId], null);

    public static CascadeResolution Conflict(IReadOnlyList<Guid> instrumentIds, string reason) =>
        new(null, instrumentIds, reason);

    public static CascadeResolution None() => new(null, [], null);
}
