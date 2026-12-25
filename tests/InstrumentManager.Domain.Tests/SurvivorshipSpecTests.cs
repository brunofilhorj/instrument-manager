using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;

namespace InstrumentManager.Domain.Tests;

public class SurvivorshipSpecTests
{
    private static readonly Guid InstrumentId = Guid.Parse("019b0000-0000-7000-8000-0000000000a0");
    private static readonly DateTimeOffset AsOf = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);

    public static IEnumerable<object[]> Cases() =>
    [
        ["mesmo-vencimento"],
        ["nome-diverge"],
        ["cdb-novo-diverge"],
        ["cdb-vigente-diverge"],
        ["isin-invalido"],
        ["lote-e-tick"],
        ["fonte-prioritaria-velha"],
        ["tudo-velho"],
        ["tolerancia"],
        ["override-manual"],
        ["reprocessamento"],
        ["correcao-retroativa"],
        ["fonte-rebaixada"],
    ];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Case_matches_the_spec(string scenario)
    {
        var engine = new SurvivorshipEngine();
        switch (scenario)
        {
            case "mesmo-vencimento":
                SameMaturity(engine);
                break;
            case "nome-diverge":
                TradeNameOverruled(engine);
                break;
            case "cdb-novo-diverge":
                NewCdbStaysPending(engine);
                break;
            case "cdb-vigente-diverge":
                IssuedRateStaysHeld(engine);
                break;
            case "isin-invalido":
                InvalidIsinHoldsTheGroup(engine);
                break;
            case "lote-e-tick":
                LotAndTickMoveTogether(engine);
                break;
            case "fonte-prioritaria-velha":
                FreshSecondSourceWins(engine);
                break;
            case "tudo-velho":
                AllStaleKeepsCurrent(engine);
                break;
            case "tolerancia":
                ToleranceCorroborates(engine);
                break;
            case "override-manual":
                ManualUntilItExpires(engine);
                break;
            case "reprocessamento":
                ReprocessWritesNothing(engine);
                break;
            case "correcao-retroativa":
                RetroactiveValidFrom(engine);
                break;
            case "fonte-rebaixada":
                OnlyChangedFieldsAreRewritten(engine);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "Caso de survivorship desconhecido.");
        }
    }

    private static void SameMaturity(SurvivorshipEngine engine)
    {
        var result = engine.Resolve(Input(
            Policy("fixedIncome.maturity"),
            null,
            Claim("fixedIncome.maturity", "inoa", "2027-01-29", 1),
            Claim("fixedIncome.maturity", "pricing", "2027-01-29", 2)));

        Assert.Equal(ResolutionOutcome.Corroborated, result.Outcome);
        Assert.NotNull(result.Next);
    }

    private static void TradeNameOverruled(SurvivorshipEngine engine)
    {
        var result = engine.Resolve(Input(
            Policy("name", Criticality.Normal),
            null,
            Claim("name", "nelogica", "EDP Energias", 1),
            Claim("name", "inoa", "Eletrobras", 2)));

        Assert.Equal(ResolutionOutcome.Overruled, result.Outcome);
        Assert.Equal("Eletrobras", result.Next!.Value.GetString());
    }

    private static void NewCdbStaysPending(SurvivorshipEngine engine)
    {
        var result = engine.Resolve(RateInput(null, "110", "112"));

        Assert.Equal(ResolutionOutcome.Pending, result.Outcome);
        Assert.Null(result.Next);
    }

    private static void IssuedRateStaysHeld(SurvivorshipEngine engine)
    {
        var current = Field("fixedIncome.indexPercent", "110");
        var result = engine.Resolve(RateInput(current, "110", "112"));

        Assert.Equal(ResolutionOutcome.Held, result.Outcome);
        Assert.Null(result.Next);
        Assert.Equal("110", current.Value.GetString());
    }

    private static void InvalidIsinHoldsTheGroup(SurvivorshipEngine engine)
    {
        const string currentIsin = "BRENBRACNOR2";
        const string brokenIsin = "BRENBRACNOR3";
        Assert.True(IsinCheckDigitValid(currentIsin));
        Assert.False(IsinCheckDigitValid(brokenIsin));

        var isin = Input(
            Policy("identifiers.ISIN", Criticality.Critical),
            Field("identifiers.ISIN", currentIsin),
            Claim("identifiers.ISIN", "inoa", brokenIsin, 1)) with
        { Rejected = true };
        var ticker = Input(
            Policy("identifiers.TICKER", Criticality.Critical),
            Field("identifiers.TICKER", "ENBR3"),
            Claim("identifiers.TICKER", "inoa", "ENBR3", 2));

        var results = engine.ResolveGroup([isin, ticker]);

        Assert.All(results, result => Assert.Null(result.Next));
        Assert.Equal(ResolutionOutcome.Held, results[0].Outcome);
        Assert.Equal(ResolutionOutcome.Held, results[1].Outcome);
    }

    private static void LotAndTickMoveTogether(SurvivorshipEngine engine)
    {
        var applied = engine.ResolveGroup(
        [
            Input(Policy("equity.lotSize", Criticality.Critical), Field("equity.lotSize", "100"), Claim("equity.lotSize", "inoa", "1000", 1)),
            Input(Policy("equity.tickSize"), Field("equity.tickSize", "0.01"), Claim("equity.tickSize", "inoa", "0.05", 2)),
        ]);
        Assert.All(applied, result => Assert.NotNull(result.Next));
        Assert.Equal("1000", applied[0].Next!.Value.GetString());
        Assert.Equal("0.05", applied[1].Next!.Value.GetString());

        var rejected = engine.ResolveGroup(
        [
            Input(Policy("equity.lotSize", Criticality.Critical), Field("equity.lotSize", "100"), Claim("equity.lotSize", "inoa", "0", 1))
                with { Rejected = true },
            Input(Policy("equity.tickSize"), Field("equity.tickSize", "0.01"), Claim("equity.tickSize", "inoa", "0.05", 2)),
        ]);
        Assert.All(rejected, result => Assert.Null(result.Next));
        Assert.Equal(ResolutionOutcome.Held, rejected[0].Outcome);
        Assert.Equal(ResolutionOutcome.Held, rejected[1].Outcome);
    }

    private static void FreshSecondSourceWins(SurvivorshipEngine engine)
    {
        var policy = Policy("name", maxAge: TimeSpan.FromDays(1));
        var priority = Claim("name", "inoa", "ENBR3", 1) with { ObservedAt = AsOf.AddDays(-3) };
        var fresh = Claim("name", "nelogica", "ENBR3F", 2);

        var result = engine.Resolve(Input(policy, Field("name", "ENBR3"), priority, fresh));

        Assert.Equal("ENBR3F", result.Next!.Value.GetString());
        Assert.Equal([Id(1)], result.StaleClaimIds);
    }

    private static void AllStaleKeepsCurrent(SurvivorshipEngine engine)
    {
        var policy = Policy("name", maxAge: TimeSpan.FromHours(1));
        var claim = Claim("name", "inoa", "EDP", 1) with { ObservedAt = AsOf.AddHours(-5) };
        var current = Field("name", "Eletrobras");

        var result = engine.Resolve(Input(policy, current, claim));

        Assert.Equal(ResolutionOutcome.Stale, result.Outcome);
        Assert.Null(result.Next);
        Assert.Equal("Eletrobras", current.Value.GetString());
    }

    private static void ToleranceCorroborates(SurvivorshipEngine engine)
    {
        var policy = Policy("fixedIncome.fixedRate", tolerance: 0.0001m);
        var result = engine.Resolve(Input(
            policy,
            null,
            Number("fixedIncome.fixedRate", "inoa", 10.5000m, 1),
            Number("fixedIncome.fixedRate", "pricing", 10.50001m, 2)));

        Assert.Equal(ResolutionOutcome.Corroborated, result.Outcome);
    }

    private static void ManualUntilItExpires(SurvivorshipEngine engine)
    {
        var policy = Policy("name");
        var source = Claim("name", "inoa", "Eletrobras", 1);
        var manual = Claim("name", KnownSources.Curatorship, "EDP", 2) with
        {
            ValidFrom = new DateOnly(2026, 12, 1),
            ValidTo = new DateOnly(2026, 12, 31),
        };
        var current = Field("name", "Eletrobras");

        var active = engine.Resolve(Input(policy, current, source, manual));
        Assert.Equal(ResolutionOutcome.Manual, active.Outcome);
        Assert.Equal("EDP", active.Next!.Value.GetString());

        var expired = manual with { ValidTo = new DateOnly(2026, 12, 6) };
        var after = engine.Resolve(Input(policy, active.Next, source, expired));
        Assert.Equal(ResolutionOutcome.Resolved, after.Outcome);
        Assert.Equal("Eletrobras", after.Next!.Value.GetString());
    }

    private static void ReprocessWritesNothing(SurvivorshipEngine engine)
    {
        var claim = Claim("name", "inoa", "Eletrobras", 1);
        var first = engine.Resolve(Input(Policy("name"), null, claim));
        var again = engine.Resolve(Input(Policy("name"), first.Next, claim));

        Assert.NotNull(first.Next);
        Assert.Null(again.Next);
    }

    private static void RetroactiveValidFrom(SurvivorshipEngine engine)
    {
        var claim = Claim("name", "inoa", "ENBR3F", 1) with { ValidFrom = new DateOnly(2020, 1, 2) };
        var result = engine.Resolve(Input(Policy("name"), Field("name", "ENBR3"), claim));

        Assert.Equal(new DateOnly(2020, 1, 2), result.Next!.ValidFrom);
        Assert.Equal(AsOf, result.Next.RecordedAt);
    }

    private static void OnlyChangedFieldsAreRewritten(SurvivorshipEngine engine)
    {
        var nameInoa = Claim("name", "inoa", "Eletrobras", 1);
        var nameOther = Claim("name", "nelogica", "EDP", 2);
        var sectorInoa = Claim("sector", "inoa", "UTIL", 3);
        var sectorOther = Claim("sector", "nelogica", "UTIL", 4);
        var original = new[] { "inoa", "nelogica" };
        var lowered = new[] { "nelogica", "inoa" };

        var nameBefore = engine.Resolve(Input(Policy("name", sourceOrder: original), null, nameInoa, nameOther));
        var sectorBefore = engine.Resolve(Input(Policy("sector", sourceOrder: original), null, sectorInoa, sectorOther));
        var nameAfter = engine.Resolve(Input(Policy("name", sourceOrder: lowered), nameBefore.Next, nameInoa, nameOther));
        var sectorAfter = engine.Resolve(Input(Policy("sector", sourceOrder: lowered), sectorBefore.Next, sectorInoa, sectorOther));

        Assert.Equal("EDP", nameAfter.Next!.Value.GetString());
        Assert.Null(sectorAfter.Next);
    }

    private static ResolveInput RateInput(ResolvedField? current, string primary, string other) =>
        Input(
            Policy("fixedIncome.indexPercent", Criticality.Critical),
            current,
            Claim("fixedIncome.indexPercent", "inoa", primary, 1),
            Claim("fixedIncome.indexPercent", "outro", other, 2, observedAt: AsOf));

    private static ResolveInput Input(FieldPolicy policy, ResolvedField? current, params ClaimRecord[] claims) =>
        new(InstrumentId, policy.Path, claims, current, policy, AsOf);

    private static FieldPolicy Policy(
        string path,
        Criticality criticality = Criticality.Normal,
        TimeSpan? maxAge = null,
        decimal? tolerance = null,
        IReadOnlyList<string>? sourceOrder = null) =>
        new(
            path,
            criticality,
            sourceOrder ?? ["inoa", "nelogica", "pricing", "outro"],
            maxAge,
            0,
            tolerance,
            SurvivorshipStrategy.PriorityThenFreshness,
            Mutability.Mutable);

    private static ResolvedField Field(string path, string value) => new(
        InstrumentId,
        path,
        JsonSerializer.SerializeToElement(value),
        Id(9),
        new DateOnly(2026, 1, 1),
        null,
        AsOf.AddDays(-1));

    private static ClaimRecord Claim(
        string path,
        string sourceId,
        string value,
        int claim,
        DateTimeOffset? observedAt = null) => new(
        Id(claim),
        InstrumentId,
        path,
        JsonSerializer.SerializeToElement(value),
        sourceId,
        observedAt ?? AsOf,
        AsOf,
        1);

    private static ClaimRecord Number(string path, string sourceId, decimal value, int claim) => new(
        Id(claim),
        InstrumentId,
        path,
        JsonSerializer.SerializeToElement(value),
        sourceId,
        AsOf,
        AsOf,
        1);

    private static Guid Id(int claim) =>
        Guid.Parse($"019b0000-0000-7000-8000-{claim:000000000000}");

    private static bool IsinCheckDigitValid(string isin)
    {
        if (isin.Length != 12)
            return false;

        var expanded = new System.Text.StringBuilder();
        foreach (var character in isin)
        {
            if (character is >= 'A' and <= 'Z')
                expanded.Append(character - 'A' + 10);
            else if (character is >= '0' and <= '9')
                expanded.Append(character);
            else
                return false;
        }

        var digits = expanded.ToString();
        var sum = 0;
        var doubleDigit = false;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var digit = digits[i] - '0';
            if (doubleDigit)
            {
                digit *= 2;
                if (digit > 9)
                    digit -= 9;
            }

            sum += digit;
            doubleDigit = !doubleDigit;
        }

        return sum % 10 == 0;
    }
}
