namespace InstrumentManager.Admin.Api.Registry;

/// <summary>
/// Regras puras do fluxo de aprovação: que transições existem, o quatro olhos e quando a versão
/// aprovada passa a valer. A persistência aplica estas regras e o banco repete as essenciais em constraint.
/// </summary>
public static class RegistryWorkflow
{
    private static readonly IReadOnlySet<(RegistryVersionStatus From, RegistryVersionStatus To)> Allowed =
        new HashSet<(RegistryVersionStatus, RegistryVersionStatus)>
        {
            (RegistryVersionStatus.Draft, RegistryVersionStatus.PendingApproval),
            (RegistryVersionStatus.PendingApproval, RegistryVersionStatus.Approved),
            (RegistryVersionStatus.PendingApproval, RegistryVersionStatus.Rejected),
            (RegistryVersionStatus.Approved, RegistryVersionStatus.Active),
            (RegistryVersionStatus.Active, RegistryVersionStatus.Superseded),
            (RegistryVersionStatus.Approved, RegistryVersionStatus.Superseded),
        };

    public static RegistryError? CheckTransition(RegistryVersionStatus from, RegistryVersionStatus to) =>
        Allowed.Contains((from, to)) ? null : RegistryError.InvalidTransition(from, to);

    /// <summary>
    /// Quem propôs não revisa, nem para aprovar nem para rejeitar. A comparação ignora caixa e espaços,
    /// igual à constraint do banco.
    /// </summary>
    public static RegistryError? CheckFourEyes(string author, string reviewer) =>
        IsSamePerson(author, reviewer) ? RegistryError.SameAuthorAndReviewer(reviewer) : null;

    /// <summary>Sem vigência futura, a versão vale assim que é aprovada.</summary>
    public static bool IsEffective(DateTimeOffset? effectiveFrom, DateTimeOffset now) =>
        effectiveFrom is null || effectiveFrom <= now;

    private static bool IsSamePerson(string author, string reviewer) =>
        string.Equals(author.Trim(), reviewer.Trim(), StringComparison.OrdinalIgnoreCase);
}
