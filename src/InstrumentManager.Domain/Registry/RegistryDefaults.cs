using InstrumentManager.Contracts;

namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Padrões do código, último degrau do fallback (Registry → última carregada → código).
/// Reproduzem a Fase 0: Inoa ativo nas seis classes da fase, a semente de política,
/// inbox de 7 dias, lotes e outbox guardados sem limpeza e nenhum escalonamento de curadoria.
/// </summary>
public static class RegistryDefaults
{
    public const int CandidateInboxDays = 7;

    public static IReadOnlyList<InstrumentKind> PhaseKinds { get; } =
    [
        InstrumentKind.Equity,
        InstrumentKind.Unit,
        InstrumentKind.BDR,
        InstrumentKind.FII,
        InstrumentKind.ETF,
        InstrumentKind.CDB,
    ];

    public static SourceProfile InoaProfile { get; } = new(
        KnownSources.Inoa,
        canCreateInstruments: true,
        targets: [new SourceTarget(PhaseKinds, pathPrefixes: [], SourceMode.Active)]);

    public static SourceProfile NelogicaProfile { get; } = NelogicaProfileForEnvironment("Production");

    public static SourceProfile NelogicaProfileForEnvironment(string? environmentName)
    {
        var mode = string.Equals(environmentName, "Local", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(environmentName, "Dev", StringComparison.OrdinalIgnoreCase)
            ? SourceMode.Shadow
            : SourceMode.Off;

        return new SourceProfile(
            KnownSources.Nelogica,
            canCreateInstruments: false,
            targets: [new SourceTarget(PhaseKinds, pathPrefixes: [], mode)]);
    }

    public static FieldPolicySet FieldPolicySet { get; } = new(FieldPolicySeed.Load());

    public static CurationSla CurationSla { get; } = new(rules: []);

    public static RetentionPolicy RetentionPolicy { get; } = new(
        sources: [],
        CandidateInboxDays,
        outboxDays: RetentionDays.KeepAll);
}
