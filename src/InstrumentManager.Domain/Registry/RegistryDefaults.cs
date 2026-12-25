using System.Text.Json;
using InstrumentManager.Contracts;

namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Padrões do código, último degrau do fallback (Registry → última carregada → código).
/// Inoa ativo nas classes da fase, com SLA de frescor de 26 h; a semente de política;
/// inbox de 7 dias; lotes 24 meses com mudança cadastral e 30 dias sem; outbox guardada sem limpeza;
/// SLA de curadoria da tabela da Fase 1.
/// </summary>
public static class RegistryDefaults
{
    /// <summary>Papel avisado quando a issue ainda não tem responsável.</summary>
    public const string CuratorRole = "curator";

    /// <summary>Papel avisado nas etapas de responsável e de alerta.</summary>
    public const string ApproverRole = "approver";

    /// <summary>Frescor do Inoa: carga diária, com folga de duas horas, em tempo de dia útil.</summary>
    public static readonly TimeSpan InoaFreshnessSla = TimeSpan.FromHours(26);

    public const int CandidateInboxDays = 7;

    /// <summary>24 meses, em dias, para lote que mudou o hash cadastral.</summary>
    public const int BatchWithCadastralChangeDays = 730;

    /// <summary>Lote sem mudança cadastral.</summary>
    public const int BatchWithoutCadastralChangeDays = 30;

    public static IReadOnlyList<InstrumentKind> PhaseKinds { get; } =
    [
        InstrumentKind.Equity,
        InstrumentKind.Unit,
        InstrumentKind.BDR,
        InstrumentKind.FII,
        InstrumentKind.ETF,
        .. InstrumentKinds.FixedIncome,
    ];

    public static SourceProfile InoaProfile { get; } = new(
        KnownSources.Inoa,
        canCreateInstruments: true,
        targets: [new SourceTarget(PhaseKinds, pathPrefixes: [], SourceMode.Active)],
        freshnessSla: InoaFreshnessSla);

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

    /// <summary>Os perfis da semente, com o modo da Nelogica conforme o ambiente.</summary>
    public static IReadOnlyList<SourceProfile> SourceProfiles(string? environmentName) =>
        [InoaProfile, NelogicaProfileForEnvironment(environmentName)];

    public static FieldPolicySet FieldPolicySet { get; } = new(FieldPolicySeed.Load());

    /// <summary>Campos do cadastro enviados por fonte que não é de cadastro: um mapa de caminho para valor.</summary>
    public static EnrichmentType InstrumentAttributes { get; } = new(
        "instrumentAttributes",
        version: 1,
        JsonSerializer.SerializeToElement(new { type = "object", minProperties = 1 }),
        EnrichmentShape.State,
        EnrichmentDestination.Claims,
        Criticality.Normal,
        audiences: ["internal"]);

    /// <summary>Os tipos da semente. Nenhum tem política: sem regra, tudo passa por aprovação.</summary>
    public static IReadOnlyList<EnrichmentType> EnrichmentTypes { get; } = [InstrumentAttributes];

    public static CurationSla CurationSla { get; } = new(
    [
        Rule(Criticality.Critical, TimeSpan.FromHours(2), TimeSpan.FromHours(4), TimeSpan.FromDays(1)),
        Rule(Criticality.Normal, TimeSpan.FromDays(1), TimeSpan.FromDays(2), TimeSpan.FromDays(3)),
        Rule(Criticality.Low, TimeSpan.FromDays(3), TimeSpan.FromDays(5), TimeSpan.FromDays(10)),
    ]);

    private static CurationSlaRule Rule(Criticality criticality, TimeSpan warning, TimeSpan owner, TimeSpan alert) =>
        new(
            criticality,
            kinds: [],
            [
                new EscalationStep(EscalationStage.Warning, warning, [CuratorRole]),
                new EscalationStep(EscalationStage.Owner, owner, [CuratorRole, ApproverRole]),
                new EscalationStep(EscalationStage.Alert, alert, [CuratorRole, ApproverRole]),
            ]);

    public static RetentionPolicy RetentionPolicy { get; } = new(
        sources:
        [
            new SourceRetention(KnownSources.Inoa, BatchWithCadastralChangeDays, BatchWithoutCadastralChangeDays),
            new SourceRetention(KnownSources.Nelogica, BatchWithCadastralChangeDays, BatchWithoutCadastralChangeDays),
        ],
        defaultRetention: new DefaultRetention(BatchWithCadastralChangeDays, BatchWithoutCadastralChangeDays),
        CandidateInboxDays,
        outboxDays: RetentionDays.KeepAll);
}
