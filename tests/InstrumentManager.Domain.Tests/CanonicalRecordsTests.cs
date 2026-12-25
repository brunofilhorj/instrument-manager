using System.Collections.Immutable;
using System.Text.Json;
using InstrumentManager.Domain;

namespace InstrumentManager.Domain.Tests;

public class CanonicalRecordsTests
{
    private static readonly Guid InstrumentId = Guid.Parse("019b0000-0000-7000-8000-000000000001");
    private static readonly Guid SecurityId = Guid.Parse("019b0000-0000-7000-8000-000000000002");
    private static readonly Guid IssuerId = Guid.Parse("019b0000-0000-7000-8000-000000000003");
    private static readonly Guid ClaimId = Guid.Parse("019b0000-0000-7000-8000-000000000004");

    [Fact]
    public void Instrument_is_immutable_and_equal_by_value()
    {
        var left = Equity();
        var right = Equity();

        Assert.Equal(left, right);
        Assert.Equal(left.GetHashCode(), right.GetHashCode());

        var renamed = left with { Name = "EDP Energias" };

        Assert.Equal("Eletrobras", left.Name);
        Assert.NotEqual(left, renamed);
    }

    [Fact]
    public void Instrument_rejects_extension_of_another_kind()
    {
        var fund = new FundExtension(ExtensionJson.SchemaVersion, null, null, null, null, null, null, null, null, null, null, null, null);

        var error = Assert.Throws<ArgumentException>(() => Equity() with { Extension = fund });

        Assert.Equal("Extension", error.ParamName);
    }

    [Fact]
    public void Security_claim_and_resolved_field_compare_by_value()
    {
        var security = new Security(SecurityId, "BRENBRACNOR2", "ON", IssuerId);
        Assert.Equal(security, security with { });

        var claim = Claim();
        Assert.Equal(claim, claim with { });
        Assert.Equal("103.5", claim.Value.GetRawText());
        Assert.NotEqual(claim, claim with { Confidence = 0.4 });

        var resolved = Resolved();
        Assert.Equal(resolved, resolved with { });
        Assert.Equal(new DateOnly(2026, 10, 28), resolved.ValidFrom);
        Assert.NotEqual(resolved.RecordedAt, resolved.ValidFrom.ToDateTime(TimeOnly.MinValue));
    }

    [Fact]
    public void Resolved_field_rejects_valid_to_before_valid_from()
    {
        var error = Assert.Throws<ArgumentException>(() => Resolved() with { ValidTo = new DateOnly(2026, 1, 1) });
        Assert.Equal("ValidTo", error.ParamName);

        Assert.Throws<ArgumentException>(() => new ResolvedField(
            InstrumentId,
            "fixedIncome.maturity",
            JsonSerializer.SerializeToElement("2027-01-29"),
            ClaimId,
            new DateOnly(2026, 10, 28),
            new DateOnly(2026, 1, 1),
            new DateTimeOffset(2026, 12, 7, 12, 0, 1, TimeSpan.Zero)));
    }

    [Fact]
    public void Normalized_identifier_keeps_venue_and_period()
    {
        var ticker = new NormalizedIdentifier(
            IdentifierType.TICKER,
            "ENBR3",
            "inoa",
            "BVMF",
            new DateOnly(2020, 1, 2),
            null);
        var same = ticker with { };
        var otherVenue = ticker with { Venue = "XBSP" };

        Assert.Equal(ticker, same);
        Assert.NotEqual(ticker, otherVenue);
    }

    [Fact]
    public void Extensions_round_trip_as_versioned_json()
    {
        InstrumentExtension equity = new EquityExtension(
            ExtensionJson.SchemaVersion,
            ShareClass.ON,
            100,
            0.01m,
            "BVMF",
            "UTIL");
        InstrumentExtension cdb = new FixedIncomeExtension(
            ExtensionJson.SchemaVersion,
            FixedIncomeType.CDB,
            true,
            RateIndexer.CDI,
            103.5m,
            null,
            new AccrualConvention(Compounding.Compound, DayCount.BusinessDays, AccrualConvention.BusinessDayBase),
            new DateOnly(2026, 10, 28),
            new DateOnly(2027, 1, 29),
            1000m,
            false,
            "No",
            ImmutableArray<ScheduleEntry>.Empty,
            null,
            false,
            null,
            0,
            new TaxExemptions(false, false, false, false));
        InstrumentExtension fund = new FundExtension(
            ExtensionJson.SchemaVersion,
            "05000005000138",
            FundCategory.RF,
            "Renda Fixa",
            null,
            "Gestora",
            "Admin",
            "Custodiante",
            1,
            2,
            1000m,
            new FundFees(0.2m, null),
            "CDI");

        AssertRoundTrip(equity, "equity");
        AssertRoundTrip(cdb, "fixedIncome");
        AssertRoundTrip(fund, "fund");
    }

    [Fact]
    public void Ntnb_type_is_written_with_its_market_name()
    {
        var json = JsonSerializer.Serialize(FixedIncomeType.NTNB);

        Assert.Equal("\"NTN-B\"", json);
        Assert.Equal(FixedIncomeType.NTNB, JsonSerializer.Deserialize<FixedIncomeType>(json));
    }

    [Fact]
    public void Extension_rejects_unknown_schema_version()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new EquityExtension(2, ShareClass.ON, null, null, null, null));

        Assert.Equal("SchemaVersion", error.ParamName);
    }

    [Fact]
    public void Extension_rejects_unknown_sentinels()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new EquityExtension(ExtensionJson.SchemaVersion, ShareClass.ON, 0, null, null, null));
        Assert.Throws<ArgumentException>(() =>
            new FixedIncomeExtension(
                ExtensionJson.SchemaVersion,
                FixedIncomeType.CDB,
                null, null, null, null, null,
                new DateOnly(1753, 1, 1),
                null, null, null, null, null, null, null, null, null, null));
        Assert.Throws<ArgumentException>(() =>
            new FundExtension(
                ExtensionJson.SchemaVersion,
                "5000005000138",
                null, null, null, null, null, null, null, null, null, null, null));
    }

    private static void AssertRoundTrip(InstrumentExtension extension, string discriminator)
    {
        var json = ExtensionJson.Serialize(extension);
        using var document = JsonDocument.Parse(json);

        Assert.Equal(ExtensionJson.SchemaVersion, document.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(discriminator, document.RootElement.GetProperty("extension").GetString());
        Assert.Equal(extension, ExtensionJson.Deserialize(json));
    }

    private static Instrument Equity() => new(
        InstrumentId,
        InstrumentKind.Equity,
        "ON",
        InstrumentStatus.Active,
        "Eletrobras",
        "BRL",
        SecurityId,
        IssuerId,
        null,
        null,
        new EquityExtension(ExtensionJson.SchemaVersion, ShareClass.ON, 100, 0.01m, "BVMF", "UTIL"));

    private static ClaimRecord Claim() => new(
        ClaimId,
        InstrumentId,
        "fixedIncome.indexPercent",
        JsonSerializer.SerializeToElement(103.5m),
        "inoa",
        new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 12, 7, 12, 0, 1, TimeSpan.Zero),
        1);

    private static ResolvedField Resolved() => new(
        InstrumentId,
        "fixedIncome.maturity",
        JsonSerializer.SerializeToElement("2027-01-29"),
        ClaimId,
        new DateOnly(2026, 10, 28),
        null,
        new DateTimeOffset(2026, 12, 7, 12, 0, 1, TimeSpan.Zero));
}
