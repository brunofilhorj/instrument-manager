namespace InstrumentManager.Domain;

/// <summary>Por que o campo ficou retido e quais claims estão em jogo.</summary>
public sealed record ConflictInfo(string Reason, IReadOnlyList<Guid> DisputedClaimIds)
{
    /// <summary>O campo não diverge: só acompanha outro do mesmo grupo, que tem o próprio conflito.</summary>
    public const string GroupReason = "grupo";

    public bool IsGroupHold => Reason == GroupReason;
}
