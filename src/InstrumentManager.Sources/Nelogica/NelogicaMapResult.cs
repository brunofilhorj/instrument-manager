namespace InstrumentManager.Sources.Nelogica;

public sealed record NelogicaMapResult(InstrumentClaimSet? ClaimSet, string? Reason, bool Quarantined)
{
    public static NelogicaMapResult Mapped(InstrumentClaimSet claimSet) => new(claimSet, null, false);

    public static NelogicaMapResult Unresolved(string reason) => new(null, Required(reason), false);

    public static NelogicaMapResult Quarantine(string reason) => new(null, Required(reason), true);

    private static string Required(string reason) =>
        string.IsNullOrWhiteSpace(reason)
            ? throw new ArgumentException("Reason is required.", nameof(reason))
            : reason;
}
