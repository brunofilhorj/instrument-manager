using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Normalizer.Identity;

/// <summary>
/// Monta o <c>dq.conflict-detected</c> de uma quarentena. A chave é um instrumento em disputa;
/// sem instrumento, é o id da quarentena.
/// </summary>
internal static class IdentityConflict
{
    public static (string Subject, DqConflictDetected Event) Create(
        Guid quarantineId,
        SourceProfile source,
        string reason,
        IReadOnlyList<Guid> instrumentIds,
        InstrumentKind? kind,
        string? instrumentName = null,
        bool canCreateInstrument = false)
    {
        var parties = instrumentIds.Distinct().ToArray();
        var subject = parties.Length == 0 ? quarantineId.ToString() : parties[0].ToString();
        var claims = parties
            .Select(id => new DisputedClaim(id.ToString(), source.SourceId, JsonSerializer.SerializeToElement(id.ToString())))
            .ToArray();

        return (subject, new DqConflictDetected(
            subject,
            DqConflictDetected.IdentityPath,
            claims,
            reason,
            DqCategory.Identity,
            Criticality: null,
            kind?.ToString(),
            instrumentName,
            CanCreateInstrument: canCreateInstrument));
    }
}
