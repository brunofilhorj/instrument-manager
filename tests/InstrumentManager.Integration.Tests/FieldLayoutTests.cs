using System.Text.Json;
using InstrumentManager.Query.Api.Instruments;
using Microsoft.Net.Http.Headers;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Formato de <c>fields</c> da Query API: funções puras, sem banco.
/// </summary>
public sealed class FieldLayoutTests
{
    [Fact]
    public void Nest_GroupsPathsBySegment()
    {
        var nested = FieldLayouts.Nest(Fields(
            ("name", "\"Cdb SA\""),
            ("fixedIncome.indexer", "\"CDI\""),
            ("fixedIncome.indexPercent", "103.5"),
            ("identifiers.ISIN", "\"BRENBRACNOR2\"")));

        Assert.Equal(["fixedIncome", "identifiers", "name"], nested.Keys);
        Assert.Equal("Cdb SA", nested["name"].GetString());
        Assert.Equal("CDI", nested["fixedIncome"].GetProperty("indexer").GetString());
        Assert.Equal(103.5m, nested["fixedIncome"].GetProperty("indexPercent").GetDecimal());
        Assert.Equal("BRENBRACNOR2", nested["identifiers"].GetProperty("ISIN").GetString());
    }

    [Fact]
    public void Nest_KeepsObjectValueAsLeaf()
    {
        var nested = FieldLayouts.Nest(Fields(("fund.fees", """{"admin": 0.5}"""), ("fund.cnpj", "\"11222333000144\"")));

        Assert.Equal(0.5m, nested["fund"].GetProperty("fees").GetProperty("admin").GetDecimal());
        Assert.Equal("11222333000144", nested["fund"].GetProperty("cnpj").GetString());
    }

    [Theory]
    [InlineData("fixedIncome", "fixedIncome.indexer")]
    [InlineData("fund.fees", "fund.fees.admin")]
    [InlineData("fixedIncome..indexer", "name")]
    public void Nest_WhenPathsCollide_Throws(string first, string second)
    {
        var fields = Fields((first, """{"admin": 0.5}"""), (second, "1"));

        Assert.Throws<InvalidOperationException>(() => FieldLayouts.Nest(fields));
    }

    [Theory]
    [InlineData(null, FieldLayout.Nested)]
    [InlineData("application/json", FieldLayout.Nested)]
    [InlineData("application/json; charset=utf-8", FieldLayout.Nested)]
    [InlineData("*/*", FieldLayout.Nested)]
    [InlineData("text/html, application/xhtml+xml, */*;q=0.8", FieldLayout.Nested)]
    [InlineData("application/vnd.instrument-manager.flat+json", FieldLayout.Flat)]
    [InlineData("APPLICATION/VND.INSTRUMENT-MANAGER.FLAT+JSON", FieldLayout.Flat)]
    [InlineData("application/json;q=0.5, application/vnd.instrument-manager.flat+json", FieldLayout.Flat)]
    [InlineData("application/vnd.instrument-manager.flat+json, application/json", FieldLayout.Flat)]
    [InlineData("application/json, application/vnd.instrument-manager.flat+json", FieldLayout.Nested)]
    [InlineData("text/csv", null)]
    [InlineData("application/json;q=0", null)]
    public void Negotiate_PicksTheLayoutFromAccept(string? accept, FieldLayout? expected)
    {
        var ranges = accept is null ? [] : MediaTypeHeaderValue.ParseList([accept]);

        Assert.Equal(expected, FieldLayouts.Negotiate(ranges));
    }

    private static Dictionary<string, JsonElement> Fields(params (string Path, string Json)[] fields) =>
        fields.ToDictionary(field => field.Path, field => JsonDocument.Parse(field.Json).RootElement.Clone());
}
