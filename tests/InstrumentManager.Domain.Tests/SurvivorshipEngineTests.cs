using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;

namespace InstrumentManager.Domain.Tests;

public class SurvivorshipEngineTests
{
    private static readonly Guid InstrumentId = Guid.Parse("019b0000-0000-7000-8000-000000000010");
    private static readonly DateTimeOffset AsOf = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);
    private readonly SurvivorshipEngine _engine = new();

    [Fact]
    public void Two_independent_sources_with_the_same_value_are_corroborated()
    {
        var result = _engine.Resolve(Input(
            Policy(),
            null,
            Claim("inoa", "2027-01-29", 1),
            Claim("pricing", "2027-01-29", 2)));

        Assert.Equal(ResolutionOutcome.Corroborated, result.Outcome);
        Assert.NotNull(result.Next);
        Assert.Equal(2, result.WinningClaimIds.Count);
        Assert.Empty(result.LosingClaimIds);
    }

    [Fact]
    public void Shared_upstream_origin_does_not_corroborate()
    {
        var left = Claim("inoa", "ENBR3", 1) with { UpstreamOrigin = "B3" };
        var right = Claim("nelogica", "ENBR3", 2) with { UpstreamOrigin = "B3" };

        var result = _engine.Resolve(Input(Policy(), null, left, right));

        Assert.Equal(ResolutionOutcome.Resolved, result.Outcome);
    }

    [Fact]
    public void Normal_divergence_keeps_the_higher_priority_source()
    {
        var result = _engine.Resolve(Input(
            Policy(Criticality.Normal),
            null,
            Claim("nelogica", "EDP", 1),
            Claim("inoa", "Eletrobras", 2)));

        Assert.Equal(ResolutionOutcome.Overruled, result.Outcome);
        Assert.Equal("Eletrobras", result.Next!.Value.GetString());
        Assert.Equal(Id(2), result.Next.WinningClaimId);
        Assert.Contains(Id(1), result.LosingClaimIds);
    }

    [Fact]
    public void Critical_divergence_without_current_value_is_pending()
    {
        var result = _engine.Resolve(Input(
            Policy(Criticality.Critical),
            null,
            Claim("inoa", "110", 1),
            Claim("outro", "112", 2)));

        Assert.Equal(ResolutionOutcome.Pending, result.Outcome);
        Assert.Null(result.Next);
        Assert.NotNull(result.Conflict);
    }

    [Fact]
    public void Critical_divergence_with_current_value_is_held()
    {
        var current = Current("110");
        var result = _engine.Resolve(Input(
            Policy(Criticality.Critical),
            current,
            Claim("inoa", "110", 1),
            Claim("outro", "112", 2)));

        Assert.Equal(ResolutionOutcome.Held, result.Outcome);
        Assert.Null(result.Next);
        Assert.Equal("divergência", result.Conflict!.Reason);
    }

    [Fact]
    public void Rejected_critical_value_is_held_and_freezes_the_group()
    {
        var isin = Input(
            Policy(Criticality.Critical, "identifiers.ISIN"),
            Current("BRENBRACNOR2"),
            Claim("inoa", "BRENBRACNOR3", 1, "identifiers.ISIN")) with
        { Rejected = true };
        var ticker = Input(
            Policy(Criticality.Critical, "identifiers.TICKER"),
            Current("ENBR3"),
            Claim("inoa", "ENBR4", 2, "identifiers.TICKER"));

        var results = _engine.ResolveGroup([isin, ticker]);

        Assert.All(results, result => Assert.Null(result.Next));
        Assert.Equal(ResolutionOutcome.Held, results[0].Outcome);
        Assert.Equal("validação", results[0].Conflict!.Reason);
        Assert.Equal(ResolutionOutcome.Held, results[1].Outcome);
        Assert.Equal("grupo", results[1].Conflict!.Reason);
    }

    [Fact]
    public void Fresh_lower_priority_source_wins_when_the_priority_claim_is_stale()
    {
        var policy = Policy(maxAge: TimeSpan.FromDays(1));
        var stale = Claim("inoa", "ENBR3", 1) with { ObservedAt = AsOf.AddDays(-3) };
        var fresh = Claim("nelogica", "ENBR3F", 2);

        var result = _engine.Resolve(Input(policy, Current("ENBR3"), stale, fresh));

        Assert.Equal(ResolutionOutcome.Resolved, result.Outcome);
        Assert.Equal("ENBR3F", result.Next!.Value.GetString());
        Assert.Equal([Id(1)], result.StaleClaimIds);
    }

    [Fact]
    public void Every_claim_past_max_age_is_stale_and_keeps_the_current_value()
    {
        var policy = Policy(maxAge: TimeSpan.FromHours(1));
        var claim = Claim("inoa", "ENBR3", 1) with { ObservedAt = AsOf.AddHours(-2) };

        var result = _engine.Resolve(Input(policy, Current("ENBR3"), claim));

        Assert.Equal(ResolutionOutcome.Stale, result.Outcome);
        Assert.Null(result.Next);
        Assert.Equal([Id(1)], result.StaleClaimIds);
    }

    [Fact]
    public void Numbers_inside_tolerance_count_as_the_same_value()
    {
        var policy = Policy(tolerance: 0.0001m);
        var result = _engine.Resolve(Input(
            policy,
            null,
            Claim("inoa", 10.5000m, 1),
            Claim("pricing", 10.50001m, 2)));

        Assert.Equal(ResolutionOutcome.Corroborated, result.Outcome);
    }

    [Fact]
    public void Curatorship_override_wins_until_it_expires()
    {
        var policy = Policy();
        var source = Claim("inoa", "Eletrobras", 1);
        var manual = Claim(KnownSources.Curatorship, "EDP", 2) with
        {
            ValidFrom = new DateOnly(2026, 12, 1),
            ValidTo = new DateOnly(2026, 12, 31),
        };

        var active = _engine.Resolve(Input(policy, Current("Eletrobras"), source, manual));
        Assert.Equal(ResolutionOutcome.Manual, active.Outcome);
        Assert.Equal("EDP", active.Next!.Value.GetString());

        var expired = manual with { ValidTo = new DateOnly(2026, 12, 6) };
        var after = _engine.Resolve(Input(policy, Current("Eletrobras"), source, expired));
        Assert.Equal(ResolutionOutcome.Resolved, after.Outcome);
        Assert.Null(after.Next);
    }

    [Fact]
    public void Same_value_does_not_open_a_new_resolved_field()
    {
        var claim = Claim("inoa", "ENBR3", 1);
        var first = _engine.Resolve(Input(Policy(), null, claim));
        var again = _engine.Resolve(Input(Policy(), first.Next, claim));

        Assert.NotNull(first.Next);
        Assert.Null(again.Next);
        Assert.Equal(ResolutionOutcome.Resolved, again.Outcome);
    }

    [Fact]
    public void Retroactive_claim_keeps_its_valid_from_and_records_at_as_of()
    {
        var claim = Claim("inoa", "ENBR3F", 1) with { ValidFrom = new DateOnly(2020, 1, 2) };

        var result = _engine.Resolve(Input(Policy(), Current("ENBR3"), claim));

        Assert.Equal(new DateOnly(2020, 1, 2), result.Next!.ValidFrom);
        Assert.Equal(AsOf, result.Next.RecordedAt);
    }

    [Fact]
    public void Low_confidence_revoked_and_future_claims_are_ignored()
    {
        var policy = Policy(minConfidence: 0.5);
        var low = Claim("nelogica", "EDP", 1) with { Confidence = 0.1 };
        var revoked = Claim("arquivo", "Outro", 2) with { Revoked = true };
        var future = Claim("pricing", "Futuro", 3) with { ValidFrom = new DateOnly(2027, 1, 1) };
        var kept = Claim("inoa", "Eletrobras", 4);

        var result = _engine.Resolve(Input(policy, null, low, revoked, future, kept));

        Assert.Equal(ResolutionOutcome.Resolved, result.Outcome);
        Assert.Equal([Id(4)], result.WinningClaimIds);
    }

    [Fact]
    public void Issued_term_keeps_the_current_value_when_a_source_changes_it()
    {
        var policy = Policy(Criticality.Critical, "fixedIncome.indexPercent", mutability: Mutability.ImmutableAfterIssue);
        var input = Input(policy, Current("110"), Claim("inoa", "112", 1, "fixedIncome.indexPercent")) with
        {
            IssuedOn = new DateOnly(2026, 10, 28),
        };

        var result = _engine.Resolve(input);

        Assert.Equal(ResolutionOutcome.Held, result.Outcome);
        Assert.Null(result.Next);
        Assert.Equal("imutável", result.Conflict!.Reason);
    }

    [Fact]
    public void Term_can_still_be_recorded_before_issue_and_on_first_write()
    {
        var policy = Policy(Criticality.Critical, mutability: Mutability.ImmutableAfterIssue);
        var beforeIssue = Input(policy, Current("110"), Claim("inoa", "112", 1)) with
        {
            IssuedOn = new DateOnly(2026, 12, 8),
        };
        var firstWrite = Input(policy, null, Claim("inoa", "110", 1)) with
        {
            IssuedOn = new DateOnly(2026, 10, 28),
        };

        var unchanged = Input(policy, Current("110"), Claim("inoa", "110", 1)) with
        {
            IssuedOn = new DateOnly(2026, 10, 28),
        };

        Assert.Equal(ResolutionOutcome.Resolved, _engine.Resolve(beforeIssue).Outcome);
        Assert.NotNull(_engine.Resolve(beforeIssue).Next);
        Assert.NotNull(_engine.Resolve(firstWrite).Next);
        Assert.Null(_engine.Resolve(unchanged).Next);
        Assert.Equal(ResolutionOutcome.Resolved, _engine.Resolve(unchanged).Outcome);
    }

    [Fact]
    public void Curatorship_can_replace_an_issued_term()
    {
        var policy = Policy(Criticality.Critical, mutability: Mutability.ImmutableAfterIssue);
        var manual = Claim(KnownSources.Curatorship, "112", 2) with
        {
            ValidFrom = new DateOnly(2026, 12, 1),
        };
        var input = Input(policy, Current("110"), Claim("inoa", "110", 1), manual) with
        {
            IssuedOn = new DateOnly(2026, 10, 28),
        };

        var result = _engine.Resolve(input);

        Assert.Equal(ResolutionOutcome.Manual, result.Outcome);
        Assert.Equal("112", result.Next!.Value.GetString());
    }

    [Fact]
    public void Resolve_is_deterministic()
    {
        var input = Input(Policy(), null, Claim("pricing", "ENBR3", 2), Claim("inoa", "ENBR3", 1));

        Assert.Equal(
            _engine.Resolve(input).WinningClaimIds,
            _engine.Resolve(input).WinningClaimIds);
    }

    private static ResolveInput Input(FieldPolicy policy, ResolvedField? current, params ClaimRecord[] claims) =>
        new(InstrumentId, policy.Path, claims, current, policy, AsOf);

    private static FieldPolicy Policy(
        Criticality criticality = Criticality.Normal,
        string path = "name",
        TimeSpan? maxAge = null,
        decimal? tolerance = null,
        double minConfidence = 0,
        Mutability mutability = Mutability.Mutable) =>
        new(
            path,
            criticality,
            ["inoa", "nelogica", "pricing"],
            maxAge,
            minConfidence,
            tolerance,
            SurvivorshipStrategy.PriorityThenFreshness,
            mutability);

    private static ResolvedField Current(string value) => new(
        InstrumentId,
        "name",
        JsonSerializer.SerializeToElement(value),
        Id(9),
        new DateOnly(2026, 1, 1),
        null,
        AsOf.AddDays(-1));

    private static ClaimRecord Claim(string sourceId, string value, int claim, string path = "name") => new(
        Id(claim),
        InstrumentId,
        path,
        JsonSerializer.SerializeToElement(value),
        sourceId,
        AsOf,
        AsOf,
        1);

    private static ClaimRecord Claim(string sourceId, decimal value, int claim) => new(
        Id(claim),
        InstrumentId,
        "name",
        JsonSerializer.SerializeToElement(value),
        sourceId,
        AsOf,
        AsOf,
        1);

    private static Guid Id(int claim) =>
        Guid.Parse($"019b0000-0000-7000-8000-{claim:000000000000}");
}
