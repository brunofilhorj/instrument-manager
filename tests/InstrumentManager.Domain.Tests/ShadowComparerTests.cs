using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Tests;

public sealed class ShadowComparerTests
{
    [Fact]
    public void Different_shadow_value_returns_divergence_without_changing_active_result()
    {
        var instrumentId = Guid.Parse("019b0000-0000-7000-8000-000000000010");
        var asOf = new DateTimeOffset(2026, 12, 17, 15, 0, 0, TimeSpan.Zero);
        var policy = new FieldPolicy(
            "name",
            Criticality.Normal,
            ["shadow-source", "active-source"],
            null,
            0,
            null,
            SurvivorshipStrategy.PriorityThenFreshness,
            Mutability.Mutable);
        var activeClaim = Claim(instrumentId, "active-source", "Active name", 1, asOf, SourceMode.Active);
        var shadowClaim = Claim(instrumentId, "shadow-source", "Shadow name", 2, asOf, SourceMode.Shadow);
        var engine = new SurvivorshipEngine();
        var input = new ResolveInput(instrumentId, "name", [activeClaim], null, policy, asOf);
        var active = engine.Resolve(input);
        var includingShadow = engine.Resolve(input with { Claims = [activeClaim, shadowClaim] });

        var divergence = new ShadowComparer().Compare(
            active,
            includingShadow,
            [activeClaim],
            [shadowClaim],
            null,
            "shadow-source");

        Assert.NotNull(divergence);
        Assert.Equal("shadow-source", divergence.SourceId);
        Assert.Equal("Active name", divergence.ActiveValue.GetString());
        Assert.Equal("Shadow name", divergence.ShadowValue.GetString());
        Assert.Equal(ResolutionOutcome.Overruled, divergence.Outcome);
        Assert.Equal("Active name", active.Next!.Value.GetString());
    }

    private static ClaimRecord Claim(
        Guid instrumentId,
        string sourceId,
        string value,
        int id,
        DateTimeOffset observedAt,
        SourceMode mode) =>
        new(
            Guid.Parse($"019b0000-0000-7000-8000-{id:000000000000}"),
            instrumentId,
            "name",
            JsonSerializer.SerializeToElement(value),
            sourceId,
            observedAt,
            observedAt,
            1,
            Mode: mode);
}
