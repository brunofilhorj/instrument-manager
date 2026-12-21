using System.Text.Json;
using InstrumentManager.Contracts;

namespace InstrumentManager.Domain;

public sealed class SurvivorshipEngine : ISurvivorshipEngine
{
    public ResolutionResult Resolve(ResolveInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!string.Equals(input.Policy.Path, input.Path, StringComparison.Ordinal))
            throw new ArgumentException("A política não é do caminho pedido.", nameof(input));

        var eligible = SelectEligible(input);
        var (fresh, stale) = SelectFresh(eligible, input.Policy.MaxAge, input.AsOf);
        var staleIds = Ids(stale);

        if (fresh.Count == 0)
            return Decide(ResolutionOutcome.Stale, null, [], [], null, staleIds);

        var manual = fresh.Where(claim => claim.SourceId == KnownSources.Curatorship).ToArray();
        if (manual.Length > 0)
            return DecideManual(input, manual, staleIds);

        if (input.Rejected && input.Policy.Criticality == Criticality.Critical)
            return Hold(input, "validação", fresh, staleIds);

        var groups = GroupByValue(fresh, input.Policy.Tolerance);
        if (groups.Count == 1)
            return DecideAgreement(input, groups[0], staleIds);

        return DecideDivergence(input, groups, fresh, staleIds);
    }

    public IReadOnlyList<ResolutionResult> ResolveGroup(IReadOnlyList<ResolveInput> group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (group.Count == 0)
            return [];

        var resolved = new ResolutionResult[group.Count];
        var blocked = false;
        for (var i = 0; i < group.Count; i++)
        {
            resolved[i] = Resolve(group[i]);
            if (resolved[i].Outcome is ResolutionOutcome.Held or ResolutionOutcome.Pending)
                blocked = true;
        }

        if (!blocked)
            return resolved;

        for (var i = 0; i < group.Count; i++)
            resolved[i] = Freeze(group[i], resolved[i]);

        return resolved;
    }

    private static ResolutionResult DecideManual(
        ResolveInput input,
        IReadOnlyList<ClaimRecord> manual,
        IReadOnlyList<Guid> staleIds)
    {
        var groups = GroupByValue(manual, input.Policy.Tolerance);
        if (groups.Count > 1)
            return Hold(input, "divergência", manual, staleIds);

        var winner = Pick(groups[0], input.Policy);
        return Apply(input, ResolutionOutcome.Manual, groups[0], [], staleIds, winner);
    }

    private static ResolutionResult DecideAgreement(
        ResolveInput input,
        IReadOnlyList<ClaimRecord> group,
        IReadOnlyList<Guid> staleIds)
    {
        if (input.Policy.Strategy == SurvivorshipStrategy.ManualOnly)
            return Hold(input, "manual", group, staleIds);

        var outcome = IndependentOrigins(group) >= 2
            ? ResolutionOutcome.Corroborated
            : ResolutionOutcome.Resolved;
        var winner = Pick(group, input.Policy);
        return Apply(input, outcome, group, [], staleIds, winner);
    }

    private static ResolutionResult DecideDivergence(
        ResolveInput input,
        List<List<ClaimRecord>> groups,
        IReadOnlyList<ClaimRecord> fresh,
        IReadOnlyList<Guid> staleIds)
    {
        var policy = input.Policy;
        if (policy.Criticality == Criticality.Critical
            || policy.Strategy is SurvivorshipStrategy.Consensus or SurvivorshipStrategy.ManualOnly)
            return Hold(input, "divergência", fresh, staleIds);

        var winner = Pick(fresh, policy);
        var winningGroup = groups.First(group => group.Contains(winner));
        var losers = fresh.Where(claim => !winningGroup.Contains(claim)).ToArray();
        return Apply(input, ResolutionOutcome.Overruled, winningGroup, losers, staleIds, winner);
    }

    private static ResolutionResult Apply(
        ResolveInput input,
        ResolutionOutcome outcome,
        IReadOnlyList<ClaimRecord> winners,
        IReadOnlyList<ClaimRecord> losers,
        IReadOnlyList<Guid> staleIds,
        ClaimRecord winner)
    {
        if (outcome != ResolutionOutcome.Manual && IsLocked(input, winner.Value))
            return Hold(input, "imutável", winners, staleIds);

        ResolvedField? next = null;
        if (input.Current is null || !ClaimValues.AreEqual(input.Current.Value, winner.Value, input.Policy.Tolerance))
        {
            next = new ResolvedField(
                input.InstrumentId,
                input.Path,
                winner.Value,
                winner.ClaimId,
                winner.ValidFrom ?? DateOnly.FromDateTime(input.AsOf.DateTime),
                null,
                input.AsOf);
        }

        return Decide(outcome, next, Ids(winners), Ids(losers), null, staleIds);
    }

    private static bool IsLocked(ResolveInput input, JsonElement value)
    {
        if (input.Policy.Mutability != Mutability.ImmutableAfterIssue)
            return false;
        if (input.Current is null || input.IssuedOn is null)
            return false;

        var asOf = DateOnly.FromDateTime(input.AsOf.DateTime);
        if (input.IssuedOn > asOf)
            return false;

        return !ClaimValues.AreEqual(input.Current.Value, value, input.Policy.Tolerance);
    }

    private static ResolutionResult Hold(
        ResolveInput input,
        string reason,
        IReadOnlyList<ClaimRecord> disputed,
        IReadOnlyList<Guid> staleIds)
    {
        var ids = Ids(disputed);
        var outcome = input.Current is null ? ResolutionOutcome.Pending : ResolutionOutcome.Held;
        return Decide(outcome, null, [], ids, new ConflictInfo(reason, ids), staleIds);
    }

    private static ResolutionResult Freeze(ResolveInput input, ResolutionResult result)
    {
        if (result.Outcome is ResolutionOutcome.Held or ResolutionOutcome.Pending)
            return result;

        var outcome = input.Current is null ? ResolutionOutcome.Pending : ResolutionOutcome.Held;
        return result with
        {
            Outcome = outcome,
            Next = null,
            Conflict = new ConflictInfo(ConflictInfo.GroupReason, result.WinningClaimIds),
        };
    }

    private static List<ClaimRecord> SelectEligible(ResolveInput input)
    {
        var asOf = DateOnly.FromDateTime(input.AsOf.DateTime);
        var kept = new List<ClaimRecord>();
        foreach (var claim in input.Claims)
        {
            if (claim.InstrumentId != input.InstrumentId
                || !string.Equals(claim.Path, input.Path, StringComparison.Ordinal))
                throw new ArgumentException("Claim de outro instrumento ou caminho.", nameof(input));

            if (claim.Revoked || claim.Confidence < input.Policy.MinConfidence)
                continue;
            if (claim.ValidFrom is not null && claim.ValidFrom > asOf)
                continue;
            if (claim.SourceId == KnownSources.Curatorship
                && claim.ValidTo is not null
                && claim.ValidTo < asOf)
                continue;

            kept.Add(claim);
        }

        return kept;
    }

    private static (List<ClaimRecord> Fresh, List<ClaimRecord> Stale) SelectFresh(
        List<ClaimRecord> eligible,
        TimeSpan? maxAge,
        DateTimeOffset asOf)
    {
        if (maxAge is null)
            return (eligible, []);

        var fresh = new List<ClaimRecord>();
        var stale = new List<ClaimRecord>();
        foreach (var claim in eligible)
        {
            if (asOf - claim.ObservedAt > maxAge.Value)
                stale.Add(claim);
            else
                fresh.Add(claim);
        }

        if (fresh.Count == 0)
            return ([], stale);

        return (fresh, stale);
    }

    private static List<List<ClaimRecord>> GroupByValue(IReadOnlyList<ClaimRecord> claims, decimal? tolerance)
    {
        var groups = new List<List<ClaimRecord>>();
        foreach (var claim in claims)
        {
            List<ClaimRecord>? match = null;
            foreach (var group in groups)
            {
                if (ClaimValues.AreEqual(group[0].Value, claim.Value, tolerance))
                {
                    match = group;
                    break;
                }
            }

            if (match is null)
            {
                match = [];
                groups.Add(match);
            }

            match.Add(claim);
        }

        return groups;
    }

    private static ClaimRecord Pick(IReadOnlyList<ClaimRecord> claims, FieldPolicy policy)
    {
        var best = claims[0];
        for (var i = 1; i < claims.Count; i++)
        {
            if (Outranks(claims[i], best, policy))
                best = claims[i];
        }

        return best;
    }

    private static bool Outranks(ClaimRecord candidate, ClaimRecord current, FieldPolicy policy)
    {
        if (policy.Strategy == SurvivorshipStrategy.LatestWins)
        {
            var freshness = CompareFreshness(candidate, current);
            if (freshness != 0)
                return freshness > 0;
            return Priority(policy, candidate.SourceId) < Priority(policy, current.SourceId);
        }

        var priority = Priority(policy, candidate.SourceId).CompareTo(Priority(policy, current.SourceId));
        if (priority != 0)
            return priority < 0;
        return CompareFreshness(candidate, current) > 0;
    }

    private static int CompareFreshness(ClaimRecord candidate, ClaimRecord current)
    {
        var observed = candidate.ObservedAt.CompareTo(current.ObservedAt);
        if (observed != 0)
            return observed;
        var recorded = candidate.RecordedAt.CompareTo(current.RecordedAt);
        if (recorded != 0)
            return recorded;
        return current.ClaimId.CompareTo(candidate.ClaimId);
    }

    private static int Priority(FieldPolicy policy, string sourceId)
    {
        for (var i = 0; i < policy.SourceOrder.Count; i++)
        {
            if (string.Equals(policy.SourceOrder[i], sourceId, StringComparison.Ordinal))
                return i;
        }

        return int.MaxValue;
    }

    private static int IndependentOrigins(IReadOnlyList<ClaimRecord> claims)
    {
        var origins = new HashSet<string>(StringComparer.Ordinal);
        foreach (var claim in claims)
            origins.Add(claim.UpstreamOrigin ?? claim.SourceId);
        return origins.Count;
    }

    private static ResolutionResult Decide(
        ResolutionOutcome outcome,
        ResolvedField? next,
        IReadOnlyList<Guid> winners,
        IReadOnlyList<Guid> losers,
        ConflictInfo? conflict,
        IReadOnlyList<Guid> staleIds) =>
        new(outcome, next, winners, losers, conflict, staleIds);

    private static Guid[] Ids(IReadOnlyList<ClaimRecord> claims)
    {
        var ids = new Guid[claims.Count];
        for (var i = 0; i < claims.Count; i++)
            ids[i] = claims[i].ClaimId;
        return ids;
    }
}
