using InstrumentManager.Sources;
using System.Text.Json;
using InstrumentManager.Sources.Inoa;

namespace InstrumentManager.Sources.Tests;

public class InoaNormalizerTests
{
    [Theory]
    [InlineData("\"2026-10-28\"", true, "2026-10-28")]
    [InlineData("\"2028-10-18T00:00:00Z\"", true, "2028-10-18")]
    [InlineData("\"2028-10-18T23:00:00-03:00\"", true, "2028-10-18")]
    [InlineData("\"2026-12-03T00:00:00.0000000Z\"", true, "2026-12-03")]
    public void Calendar_date_uses_the_literal_day(string json, bool hasDate, string expected)
    {
        var date = InoaNormalizer.CalendarDate(Json(json), hasDate);

        Assert.Equal(DateOnly.Parse(expected), date);
    }

    [Theory]
    [InlineData("\"Unset\"", true)]
    [InlineData("\"0\"", true)]
    [InlineData("0", true)]
    [InlineData("\"1753-01-01\"", true)]
    [InlineData("\"2999-12-31\"", true)]
    [InlineData("\"9999-12-31\"", true)]
    [InlineData("null", true)]
    [InlineData("\"2026-04-16\"", false)]
    [InlineData("\"9999-12-31\"", false)]
    public void Sentinel_or_absent_date_is_unknown(string json, bool hasDate)
    {
        Assert.Null(InoaNormalizer.CalendarDate(Json(json), hasDate));
    }

    [Fact]
    public void Issue_date_after_today_fails_validation()
    {
        var today = new DateOnly(2026, 12, 8);
        var issue = InoaNormalizer.CalendarDate("2026-12-09", hasDate: true);

        Assert.Equal(new DateOnly(2026, 12, 9), issue);
        Assert.True(InoaNormalizer.IsFutureIssue(issue!.Value, today));
        Assert.False(InoaNormalizer.IsFutureIssue(today, today));
    }

    [Fact]
    public void Cnpj_restores_the_leading_zero_and_checks_the_digits()
    {
        Assert.Equal("05000005000138", PayloadValues.Cnpj("5000005000138"));
        Assert.Equal("05000005000138", PayloadValues.Cnpj("05.000.005/0001-38"));
        Assert.Equal("05000005000138", PayloadValues.Cnpj(Json("5000005000138")));
        Assert.Null(PayloadValues.Cnpj("0"));
        Assert.Null(PayloadValues.Cnpj(Json("0")));
        Assert.Null(PayloadValues.Cnpj("11222333000144"));
        Assert.Null(PayloadValues.Cnpj("Unset"));
        Assert.Null(PayloadValues.Cnpj((string?)null));
    }

    [Fact]
    public void Text_collapses_padding_and_drops_unset()
    {
        Assert.Equal("ENERGIAS BR ON NM", PayloadValues.Text("ENERGIAS BR ON      NM"));
        Assert.Equal("ON NM", PayloadValues.Text("  ON      NM  "));
        Assert.Null(PayloadValues.Text("Unset"));
        Assert.Null(PayloadValues.Text("0"));
        Assert.Null(PayloadValues.Text("   "));
        Assert.Null(PayloadValues.Text(Json("null")));
    }

    [Theory]
    [InlineData("BR", "BR")]
    [InlineData("br", "BR")]
    [InlineData(" BRA ", "BR")]
    [InlineData("US", "US")]
    [InlineData("Unset", null)]
    [InlineData(null, null)]
    public void Country_uses_the_same_code_for_br_and_bra(string? raw, string? expected)
    {
        Assert.Equal(expected, InoaNormalizer.Country(raw));
    }

    [Theory]
    [InlineData("author")]
    [InlineData("lastEditor")]
    [InlineData("lastPrice")]
    [InlineData("lastAvgPrice")]
    [InlineData("lastPriceDateTime")]
    [InlineData("lastClosingPrice")]
    [InlineData("lastClosingPriceDateTime")]
    [InlineData("lastAdjustedPrice")]
    [InlineData("previousAdjustedPrice")]
    [InlineData("businessDaysUntilMaturity")]
    [InlineData("daysToSettlement")]
    [InlineData("reportDate")]
    [InlineData("origin")]
    [InlineData("lastUpdateTime")]
    public void Daily_and_personal_fields_stay_out_of_the_cadastral_hash(string fieldName)
    {
        Assert.True(InoaNormalizer.ExcludedFromCadastralHash(fieldName));
    }

    [Fact]
    public void Cadastral_hash_ignores_daily_fields_personal_data_and_emails()
    {
        var noisy = Json("""
            {
              "symbol": "ENBR3F",
              "lastPrice": 10,
              "daysToSettlement": 2,
              "businessDaysUntilMaturity": 30,
              "origin": "BVBG",
              "author": "ana",
              "lastEditor": "redacted@example.com",
              "contact": "falar com redacted@example.com",
              "market": { "abbreviation": "FRA", "author": "x", "lastUpdateTime": "2026-12-04T00:00:00Z" }
            }
            """);
        var kept = Json("""
            {
              "market": { "abbreviation": "FRA" },
              "symbol": "ENBR3F"
            }
            """);
        var otherSymbol = Json("""{ "symbol": "ENBR3", "market": { "abbreviation": "FRA" } }""");

        Assert.Equal(InoaNormalizer.CadastralHash(noisy), InoaNormalizer.CadastralHash(kept));
        Assert.Equal(InoaNormalizer.CadastralHash(kept), InoaNormalizer.CadastralHash(kept));
        Assert.NotEqual(InoaNormalizer.CadastralHash(kept), InoaNormalizer.CadastralHash(otherSymbol));
        Assert.False(InoaNormalizer.ExcludedFromCadastralHash("symbol"));
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
