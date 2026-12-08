namespace InstrumentManager.Sources.Inoa;

public sealed record InoaMapResult(InstrumentClaimSet? ClaimSet, string? Reason, bool OutOfScope)
{
    public static InoaMapResult Mapped(InstrumentClaimSet claimSet) => new(claimSet, null, false);

    public static InoaMapResult Ignored(string reason) => new(null, Required(reason), true);

    public static InoaMapResult Unresolved(string reason) => new(null, Required(reason), false);

    private static string Required(string reason) =>
        string.IsNullOrWhiteSpace(reason)
            ? throw new ArgumentException("Motivo vazio.", nameof(reason))
            : reason;
}
