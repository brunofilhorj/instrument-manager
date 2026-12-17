using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain;

/// <summary>
/// Compares two survivorship results without changing the Active result.
/// </summary>
public sealed class ShadowComparer
{
    /// <summary>
    /// Returns the Shadow source's value and the hypothetical outcome when winners or outcomes differ.
    /// </summary>
    public ShadowDivergence? Compare(
        ResolutionResult active,
        ResolutionResult includingShadow,
        IReadOnlyList<ClaimRecord> activeClaims,
        IReadOnlyList<ClaimRecord> shadowClaims,
        ResolvedField? current,
        string sourceId)
    {
        ArgumentNullException.ThrowIfNull(active);
        ArgumentNullException.ThrowIfNull(includingShadow);
        ArgumentNullException.ThrowIfNull(activeClaims);
        ArgumentNullException.ThrowIfNull(shadowClaims);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        if (active.Outcome == includingShadow.Outcome
            && SameWinners(active.WinningClaimIds, includingShadow.WinningClaimIds))
            return null;

        var sourceClaims = shadowClaims
            .Where(claim =>
                claim.Mode == SourceMode.Shadow
                && string.Equals(claim.SourceId, sourceId, StringComparison.Ordinal))
            .OrderByDescending(claim => claim.ObservedAt)
            .ToArray();
        if (sourceClaims.Length == 0)
            throw new ArgumentException("No Shadow claim exists for the compared source.", nameof(shadowClaims));

        var shadowValue = sourceClaims[0].Value;
        var activeValue = ValueOf(active, activeClaims, current) ?? JsonSerializer.SerializeToElement<object?>(null);

        return new ShadowDivergence(sourceId, activeValue, shadowValue, includingShadow.Outcome);
    }

    private static bool SameWinners(IReadOnlyList<Guid> left, IReadOnlyList<Guid> right) =>
        left.Count == right.Count && left.ToHashSet().SetEquals(right);

    private static JsonElement? ValueOf(
        ResolutionResult result,
        IReadOnlyList<ClaimRecord> claims,
        ResolvedField? current)
    {
        if (result.Next is not null)
            return result.Next.Value;

        foreach (var claimId in result.WinningClaimIds)
        {
            var winner = claims.FirstOrDefault(claim => claim.ClaimId == claimId);
            if (winner is not null)
                return winner.Value;
        }

        return current?.Value;
    }
}
