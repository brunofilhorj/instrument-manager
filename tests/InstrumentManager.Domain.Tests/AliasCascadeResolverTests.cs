using InstrumentManager.Domain;

namespace InstrumentManager.Domain.Tests;

public class AliasCascadeResolverTests
{
    private static readonly Guid Standard = Guid.Parse("019b0000-0000-7000-8000-0000000000a1");
    private static readonly Guid Fractional = Guid.Parse("019b0000-0000-7000-8000-0000000000a2");
    private static readonly Guid Cdb = Guid.Parse("019b0000-0000-7000-8000-0000000000b1");
    private static readonly Guid Other = Guid.Parse("019b0000-0000-7000-8000-0000000000b2");

    private const string Isin = "BRENBRACNOR2";

    [Fact]
    public void Cascade_follows_line_isin_ticker_then_hash_for_every_kind()
    {
        CascadeStep[] expected =
        [
            CascadeStep.VendorId,
            CascadeStep.Line,
            CascadeStep.Isin,
            CascadeStep.Ticker,
            CascadeStep.SyntheticHash,
        ];

        foreach (var kind in Enum.GetValues<InstrumentKind>())
            Assert.Equal(expected, AliasCascadeResolver.Steps(kind));
    }

    [Fact]
    public void Vendor_id_matches_first_and_is_scoped_to_its_source()
    {
        var known = new[]
        {
            Alias(Standard, IdentifierType.VENDOR_ID, "same-id", sourceSystem: "inoa"),
            Alias(Fractional, IdentifierType.VENDOR_ID, "same-id", sourceSystem: "nelogica"),
        };

        var result = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.VENDOR_ID, "same-id", sourceSystem: "nelogica")],
            known);

        Assert.Equal(Fractional, result.InstrumentId);
    }

    [Fact]
    public void Enbr3_matches_by_b3_security_id_when_the_isin_is_shared()
    {
        var result = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.B3_SECURITY_ID, "A"), Id(IdentifierType.ISIN, Isin), Id(IdentifierType.TICKER, "ENBR3")],
            EnbrBook());

        Assert.True(result.IsMatch);
        Assert.Equal(Standard, result.InstrumentId);
    }

    [Fact]
    public void New_line_with_a_shared_isin_does_not_attach_to_the_sibling()
    {
        var known = new[]
        {
            Alias(Standard, IdentifierType.B3_SECURITY_ID, "A", segment: "standard"),
            Alias(Standard, IdentifierType.ISIN, Isin, segment: "standard"),
            Alias(Standard, IdentifierType.TICKER, "ENBR3", venue: "BVMF", segment: "standard"),
        };

        var result = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [
                Id(IdentifierType.B3_SECURITY_ID, "B"),
                Id(IdentifierType.ISIN, Isin),
                Id(IdentifierType.TICKER, "ENBR3F"),
            ],
            known);

        Assert.True(result.IsNone);
    }

    [Fact]
    public void Enbr3f_matches_by_its_own_b3_security_id()
    {
        var result = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.B3_SECURITY_ID, "B"), Id(IdentifierType.ISIN, Isin), Id(IdentifierType.TICKER, "ENBR3F")],
            EnbrBook());

        Assert.Equal(Fractional, result.InstrumentId);
    }

    [Fact]
    public void Shared_isin_uses_the_ticker_to_choose_the_line()
    {
        var standard = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.ISIN, Isin), Id(IdentifierType.TICKER, "ENBR3")],
            EnbrBook());
        var fractional = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.ISIN, Isin), Id(IdentifierType.TICKER, "ENBR3F")],
            EnbrBook());

        Assert.Equal(Standard, standard.InstrumentId);
        Assert.Equal(Fractional, fractional.InstrumentId);
    }

    [Fact]
    public void Shared_isin_without_ticker_or_segment_is_a_conflict()
    {
        var result = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.ISIN, Isin)],
            EnbrBook());

        Assert.True(result.IsConflict);
        Assert.Null(result.InstrumentId);
        Assert.Equal([Standard, Fractional], result.InstrumentIds.OrderBy(id => id).ToArray());
    }

    [Fact]
    public void Segment_chooses_the_line_when_the_ticker_is_absent()
    {
        var result = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.ISIN, Isin)],
            EnbrBook(),
            segment: "fractional");

        Assert.Equal(Fractional, result.InstrumentId);
    }

    [Fact]
    public void Isin_that_contradicts_the_ticker_is_a_conflict()
    {
        var result = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.ISIN, Isin), Id(IdentifierType.TICKER, "PETR4")],
            EnbrBook());

        Assert.True(result.IsConflict);
        Assert.Contains(Standard, result.InstrumentIds);
        Assert.Contains(Fractional, result.InstrumentIds);
    }

    [Fact]
    public void Cdb_matches_by_cetip_and_disagreement_with_the_hash_is_a_conflict()
    {
        var known = new AliasCandidate[]
        {
            Alias(Cdb, IdentifierType.CETIP_CODE, "CDBR260086U"),
            Alias(Cdb, IdentifierType.SYNTHETIC_HASH, "hash-cdb"),
            Alias(Other, IdentifierType.SYNTHETIC_HASH, "hash-other"),
        };

        var byCetip = AliasCascadeResolver.Resolve(
            InstrumentKind.CDB,
            [Id(IdentifierType.CETIP_CODE, "CDBR260086U")],
            known);
        var byHash = AliasCascadeResolver.Resolve(
            InstrumentKind.CDB,
            [Id(IdentifierType.SYNTHETIC_HASH, "hash-other")],
            known);
        var clash = AliasCascadeResolver.Resolve(
            InstrumentKind.CDB,
            [Id(IdentifierType.CETIP_CODE, "CDBR260086U"), Id(IdentifierType.SYNTHETIC_HASH, "hash-other")],
            known);

        Assert.Equal(Cdb, byCetip.InstrumentId);
        Assert.Equal(Other, byHash.InstrumentId);
        Assert.True(clash.IsConflict);
        Assert.Contains(Cdb, clash.InstrumentIds);
        Assert.Contains(Other, clash.InstrumentIds);
    }

    [Fact]
    public void Line_identifiers_that_point_to_different_instruments_conflict()
    {
        var known = new[]
        {
            Alias(Standard, IdentifierType.B3_SECURITY_ID, "A"),
            Alias(Fractional, IdentifierType.CETIP_CODE, "CETIP-F"),
        };

        var result = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.B3_SECURITY_ID, "A"), Id(IdentifierType.CETIP_CODE, "CETIP-F")],
            known);

        Assert.True(result.IsConflict);
        Assert.Equal("Identificadores de linha apontam para instrumentos diferentes.", result.Reason);
    }

    [Fact]
    public void Unknown_identifiers_do_not_match()
    {
        var result = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.B3_SECURITY_ID, "missing")],
            EnbrBook());

        Assert.True(result.IsNone);
    }

    [Fact]
    public void Current_ticker_ignores_the_closed_alias()
    {
        var known = new[]
        {
            Alias(Standard, IdentifierType.TICKER, "ENBR3", validTo: new DateOnly(2024, 12, 31)),
            Alias(Fractional, IdentifierType.TICKER, "ENBR3"),
        };

        var result = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.TICKER, "ENBR3")],
            known);

        Assert.Equal(Fractional, result.InstrumentId);
    }

    [Fact]
    public void Historical_ticker_matches_the_closed_period()
    {
        var known = new[]
        {
            Alias(Standard, IdentifierType.TICKER, "ENBR3", validFrom: new DateOnly(2020, 1, 2), validTo: new DateOnly(2024, 12, 31)),
            Alias(Fractional, IdentifierType.TICKER, "ENBR3", validFrom: new DateOnly(2025, 1, 2)),
        };

        var result = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.TICKER, "ENBR3", validFrom: new DateOnly(2024, 6, 1), validTo: new DateOnly(2024, 6, 30))],
            known);

        Assert.Equal(Standard, result.InstrumentId);
    }

    [Fact]
    public void Ticker_venue_must_agree_when_both_sides_have_one()
    {
        var known = new[]
        {
            Alias(Standard, IdentifierType.TICKER, "ENBR3", venue: "BVMF"),
        };

        var otherVenue = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.TICKER, "ENBR3", venue: "XBSP")],
            known);
        var sameVenue = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.TICKER, "ENBR3", venue: "bvmf")],
            known);

        Assert.True(otherVenue.IsNone);
        Assert.Equal(Standard, sameVenue.InstrumentId);
    }

    [Fact]
    public void Closed_line_alias_does_not_hide_the_current_one()
    {
        var known = new[]
        {
            Alias(Standard, IdentifierType.B3_SECURITY_ID, "A", validTo: new DateOnly(2024, 12, 31)),
            Alias(Fractional, IdentifierType.B3_SECURITY_ID, "A"),
        };

        var result = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.B3_SECURITY_ID, "A")],
            known);

        Assert.Equal(Fractional, result.InstrumentId);
    }

    [Fact]
    public void Reference_without_a_kind_matches_by_ticker_or_by_ticker_and_shared_isin()
    {
        Assert.Equal(Fractional, AliasCascadeResolver.ResolveReference([Id(IdentifierType.TICKER, "ENBR3F")], EnbrBook()).InstrumentId);
        Assert.Equal(Fractional, AliasCascadeResolver.ResolveReference(
            [Id(IdentifierType.ISIN, Isin), Id(IdentifierType.TICKER, "ENBR3F")], EnbrBook()).InstrumentId);
        Assert.True(AliasCascadeResolver.ResolveReference([Id(IdentifierType.TICKER, "ZZZZ3")], EnbrBook()).IsNone);
    }

    [Fact]
    public void Reference_with_only_a_shared_isin_is_a_conflict() =>
        Assert.True(AliasCascadeResolver.ResolveReference([Id(IdentifierType.ISIN, Isin)], EnbrBook()).IsConflict);

    [Fact]
    public void Reference_to_a_line_not_registered_yet_does_not_fall_on_its_sibling()
    {
        var onlyStandard = EnbrBook().Where(alias => alias.InstrumentId == Standard).ToArray();

        Assert.Equal(Standard, AliasCascadeResolver.ResolveReference([Id(IdentifierType.ISIN, Isin)], onlyStandard).InstrumentId);
        Assert.True(AliasCascadeResolver.ResolveReference(
            [Id(IdentifierType.ISIN, Isin), Id(IdentifierType.TICKER, "ENBR3F")], onlyStandard).IsNone);
    }

    [Fact]
    public void New_security_id_with_the_same_ticker_and_isin_is_the_same_line()
    {
        var result = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.B3_SECURITY_ID, "A2"), Id(IdentifierType.ISIN, Isin), Id(IdentifierType.TICKER, "ENBR3")],
            EnbrBook());

        Assert.Equal(Standard, result.InstrumentId);
    }

    [Theory]
    [InlineData(InstrumentKind.Equity, "Cash", "cash", false)]
    [InlineData(InstrumentKind.Equity, "Cash", "EquityForward", true)]
    [InlineData(InstrumentKind.Equity, "Cash", null, false)]
    [InlineData(InstrumentKind.Equity, null, "EquityForward", false)]
    [InlineData(InstrumentKind.Debenture, "Cash", "Forward", false)]
    public void New_security_id_with_the_same_ticker_and_isin_in_another_market_is_a_conflict(
        InstrumentKind kind, string? knownMarket, string? market, bool isConflict)
    {
        var known = EnbrBook()
            .Where(alias => alias.InstrumentId == Standard)
            .Select(alias => alias with { Market = knownMarket })
            .ToArray();

        var result = AliasCascadeResolver.Resolve(
            kind,
            [Id(IdentifierType.B3_SECURITY_ID, "A2"), Id(IdentifierType.ISIN, Isin), Id(IdentifierType.TICKER, "ENBR3")],
            known,
            market: market);

        Assert.Equal(isConflict, result.IsConflict);
        Assert.Equal(!isConflict, result.IsMatch);
        Assert.Equal([Standard], isConflict ? result.InstrumentIds : [result.InstrumentId!.Value]);
        // O ticker já tem dono: não dá para criar outro instrumento com ele.
        Assert.False(result.CanBeNew);
    }

    [Theory]
    [InlineData(IdentifierType.ISIN, "BRPETRACNPR6")]
    [InlineData(IdentifierType.CETIP_CODE, "NEW-CETIP")]
    public void New_security_id_with_another_isin_or_another_line_code_is_a_conflict(IdentifierType type, string value)
    {
        List<NormalizedIdentifier> incoming =
            [Id(IdentifierType.B3_SECURITY_ID, "A2"), Id(IdentifierType.TICKER, "ENBR3"), Id(type, value)];
        if (type != IdentifierType.ISIN)
            incoming.Add(Id(IdentifierType.ISIN, Isin));

        Assert.True(AliasCascadeResolver.Resolve(InstrumentKind.Equity, incoming, EnbrBook()).IsConflict);
    }

    [Theory]
    [InlineData(InstrumentKind.Equity, "Cash", true)]
    [InlineData(InstrumentKind.Equity, "OddLot", false)]
    [InlineData(InstrumentKind.Equity, null, false)]
    [InlineData(InstrumentKind.Debenture, "Cash", false)]
    public void New_ticker_with_the_isin_and_market_of_another_line_is_a_conflict(
        InstrumentKind kind, string? market, bool isConflict)
    {
        var known = EnbrBook()
            .Where(alias => alias.InstrumentId == Standard)
            .Select(alias => alias with { Market = "Cash" })
            .ToArray();

        var result = AliasCascadeResolver.Resolve(
            kind,
            [Id(IdentifierType.B3_SECURITY_ID, "C"), Id(IdentifierType.ISIN, Isin), Id(IdentifierType.TICKER, "EDPB3")],
            known,
            market: market);

        Assert.Equal(isConflict, result.IsConflict);
        Assert.Equal(!isConflict, result.IsNone);
        if (isConflict)
            Assert.Equal([Standard], result.InstrumentIds);
        Assert.Equal(isConflict, result.CanBeNew);
    }

    [Fact]
    public void New_ticker_on_a_known_vendor_id_cannot_be_another_instrument()
    {
        var known = EnbrBook()
            .Where(alias => alias.InstrumentId == Standard)
            .Append(Alias(Standard, IdentifierType.VENDOR_ID, "V-1", sourceSystem: "inoa"))
            .Select(alias => alias with { Market = "Cash" })
            .ToArray();

        var result = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [
                Id(IdentifierType.VENDOR_ID, "V-1") with { SourceSystem = "inoa" },
                Id(IdentifierType.B3_SECURITY_ID, "C"),
                Id(IdentifierType.ISIN, Isin),
                Id(IdentifierType.TICKER, "EDPB3"),
            ],
            known,
            market: "Cash");

        Assert.True(result.IsConflict);
        Assert.False(result.CanBeNew);
    }

    [Fact]
    public void Old_line_with_a_ticker_the_instrument_lost_still_matches_by_the_line()
    {
        var changedOn = new DateOnly(2026, 5, 18);
        AliasCandidate[] known =
        [
            .. EnbrBook().Where(alias => alias.Value != "ENBR3"),
            Alias(Standard, IdentifierType.TICKER, "ENBR3", segment: "standard", validTo: changedOn),
            Alias(Standard, IdentifierType.TICKER, "ENBX3", segment: "standard", validFrom: changedOn),
            Alias(Other, IdentifierType.TICKER, "ENBR3", segment: "standard", validFrom: changedOn),
        ];

        var result = AliasCascadeResolver.Resolve(
            InstrumentKind.Equity,
            [Id(IdentifierType.B3_SECURITY_ID, "A"), Id(IdentifierType.ISIN, Isin), Id(IdentifierType.TICKER, "ENBR3")],
            known);

        Assert.Equal(Standard, result.InstrumentId);
    }

    private static IReadOnlyList<AliasCandidate> EnbrBook() =>
    [
        Alias(Standard, IdentifierType.B3_SECURITY_ID, "A", segment: "standard"),
        Alias(Standard, IdentifierType.ISIN, Isin, segment: "standard"),
        Alias(Standard, IdentifierType.TICKER, "ENBR3", venue: "BVMF", segment: "standard"),
        Alias(Fractional, IdentifierType.B3_SECURITY_ID, "B", segment: "fractional"),
        Alias(Fractional, IdentifierType.ISIN, Isin, segment: "fractional"),
        Alias(Fractional, IdentifierType.TICKER, "ENBR3F", venue: "BVMF", segment: "fractional"),
    ];

    private static NormalizedIdentifier Id(
        IdentifierType type,
        string value,
        string? venue = null,
        DateOnly? validFrom = null,
        DateOnly? validTo = null,
        string? sourceSystem = "inoa") =>
        new(type, value, sourceSystem, venue, validFrom, validTo);

    private static AliasCandidate Alias(
        Guid instrumentId,
        IdentifierType type,
        string value,
        string? venue = null,
        string? segment = null,
        DateOnly? validFrom = null,
        DateOnly? validTo = null,
        string? sourceSystem = null) =>
        new(instrumentId, type, value, venue, segment, validFrom, validTo, sourceSystem);
}
