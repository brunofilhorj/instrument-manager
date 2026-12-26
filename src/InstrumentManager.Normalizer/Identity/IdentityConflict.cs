using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Normalizer.Identity;

/// <summary>
/// Monta o <c>dq.conflict-detected</c> de uma quarentena. A chave é um instrumento em disputa;
/// sem instrumento, é o id da quarentena.
/// </summary>
internal static class IdentityConflict
{
    /// <param name="parties">Os instrumentos em disputa, na ordem da quarentena.</param>
    /// <param name="incoming">O que a fonte mandou; nulo quando o mapeamento não chegou a uma linha.</param>
    public static (string Subject, DqConflictDetected Event) Create(
        Guid quarantineId,
        SourceProfile source,
        string reason,
        IReadOnlyList<(Guid InstrumentId, IdentityParty Party)> parties,
        IdentityParty? incoming,
        bool canCreateInstrument = false)
    {
        var subject = parties.Count == 0 ? quarantineId.ToString() : parties[0].InstrumentId.ToString();
        var claims = parties
            .Select(party => new DisputedClaim(party.InstrumentId.ToString(), source.SourceId, party.Party.ToJson()))
            .ToArray();

        return (subject, new DqConflictDetected(
            subject,
            DqConflictDetected.IdentityPath,
            claims,
            reason,
            DqCategory.Identity,
            Criticality: null,
            incoming?.Kind,
            // The issue is keyed by the instrument, so it carries the name of the instrument and not of the line.
            parties.Count == 0 ? incoming?.Name : parties[0].Party.Name,
            CanCreateInstrument: canCreateInstrument,
            Incoming: incoming?.ToJson(),
            QuarantineId: quarantineId.ToString()));
    }
}
