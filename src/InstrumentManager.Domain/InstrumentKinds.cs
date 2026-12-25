namespace InstrumentManager.Domain;

/// <summary>Families of instrument classes, so each rule asks for the family instead of listing products.</summary>
public static class InstrumentKinds
{
    public static IReadOnlyList<InstrumentKind> FixedIncome { get; } =
    [
        InstrumentKind.CDB,
        InstrumentKind.LF,
        InstrumentKind.LCI,
        InstrumentKind.LCA,
        InstrumentKind.LCD,
        InstrumentKind.CRI,
        InstrumentKind.CRA,
        InstrumentKind.Debenture,
        InstrumentKind.GovernmentBond,
    ];

    public static bool IsFixedIncome(this InstrumentKind kind) => FixedIncome.Contains(kind);
}
