using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using InstrumentManager.Contracts;
using InstrumentManager.Sources;

namespace InstrumentManager.Sources.Tests;

public sealed class EnrichmentMapperTests
{
    private const string Item = """
        {
          "sourceId": "parceiro",
          "type": "analysis",
          "schemaVersion": 1,
          "itemKey": "A-1",
          "operation": "Upsert",
          "references": [{ "refId": "main", "identifiers": [{ "type": "TICKER", "value": " ENBR3 " }], "required": true }],
          "observedAt": "2026-12-22T10:00:00-03:00",
          "payload": { "score": 10.50 }
        }
        """;

    [Fact]
    public void Maps_an_item_that_only_has_a_ticker_and_content()
    {
        var submission = Assert.Single(Map(Item)).Enrichment!;

        Assert.Equal(("parceiro", "analysis", 1, "A-1"), (submission.SourceId, submission.Type, submission.SchemaVersion, submission.ItemKey));
        Assert.Equal(EnrichmentOperation.Upsert, submission.Operation);
        Assert.Equal(new DateTimeOffset(2026, 12, 22, 13, 0, 0, TimeSpan.Zero), submission.ObservedAt);
        var reference = Assert.Single(submission.References);
        Assert.True(reference.Required);
        Assert.Equal(new EnrichmentIdentifier("TICKER", "ENBR3"), Assert.Single(reference.Identifiers));
        Assert.Equal("10.50", submission.Payload.GetProperty("score").GetRawText());
    }

    [Theory]
    [InlineData("TICKER", "enbr3 ", "ENBR3")]
    [InlineData("ISIN", " brenbracnor2", "BRENBRACNOR2")]
    [InlineData("CVM_CNPJ_SUBCLASS", "11.222.333/0001-81", "11222333000181")]
    [InlineData("INTERNAL_CODE", " Deb abcd29 ", "Deb abcd29")]
    [InlineData("ISIN", "BRENBRACNOR3", null)]
    [InlineData("CVM_CNPJ_SUBCLASS", "11222333000182", null)]
    public void Identifiers_are_normalized_by_type(string type, string value, string? expected)
    {
        var result = Assert.Single(Map(With(
            "references", JsonNode.Parse($$"""[{"refId":"a","identifiers":[{"type":"{{type}}","value":"{{value}}"}],"required":true}]"""))));

        Assert.Equal(expected, result.Enrichment?.References[0].Identifiers[0].Value);
        if (expected is null)
            Assert.Contains($"invalid {type}", result.Reason);
    }

    [Fact]
    public void What_is_written_in_the_canonical_format_is_read_back()
    {
        var submission = Assert.Single(Map(Item)).Enrichment!;

        var again = Assert.Single(Map(Encoding.UTF8.GetString(EnrichmentFormats.Write(submission)))).Enrichment!;

        Assert.Equal(EnrichmentFormats.Write(submission), EnrichmentFormats.Write(again));
        Assert.Equal("ENBR3", again.References[0].Identifiers[0].Value);
    }

    [Fact]
    public void A_bad_item_does_not_refuse_the_others_of_the_array()
    {
        var results = Map($"[{Item}, {With("type", "")}, 7, null, {With("itemKey", "A-2")}]");

        Assert.Equal(["A-1", null, null, null, "A-2"], results.Select(result => result.Enrichment?.ItemKey));
        Assert.All(results.Where(result => result.Enrichment is null), result =>
        {
            Assert.Equal(MappingDiscard.Unmapped, result.Discard);
            Assert.StartsWith("Invalid enrichment item: ", result.Reason);
        });
        Assert.Empty(results.ClaimSets());
    }

    [Theory]
    [InlineData("sourceId", "\"outra\"", "is not the source of the batch")]
    [InlineData("schemaVersion", "0", "schemaVersion")]
    [InlineData("itemKey", "\" \"", "itemKey")]
    [InlineData("operation", "\"Delete\"", "operation")]
    [InlineData("operation", "9", "operation")]
    [InlineData("observedAt", "\"2026-12-22T10:00:00\"", "no UTC offset")]
    [InlineData("observedAt", "\"2026-12-22\"", "no UTC offset")]
    [InlineData("payload", "null", "payload")]
    [InlineData("references", "null", "references")]
    [InlineData("references", "[null]", "references[0]")]
    [InlineData("references", """[{"refId":"a","identifiers":[],"required":true}]""", "no identifiers")]
    [InlineData("references", """[{"refId":"a","identifiers":[{"type":"RIC","value":"X"}],"required":true}]""", "unknown identifier type 'RIC'")]
    [InlineData("references", """[{"refId":"a","identifiers":[{"type":"ISIN","value":" "}],"required":true}]""", "blank ISIN")]
    [InlineData("references", """[{"refId":"a","identifiers":[{"type":"ISIN","value":"X"}]}]""", "required")]
    [InlineData(
        "references",
        """[{"refId":"a","identifiers":[{"type":"TICKER","value":"X"}],"required":true},{"refId":"a","identifiers":[{"type":"TICKER","value":"Y"}],"required":true}]""",
        "refId 'a' is repeated")]
    public void Refuses_what_breaks_the_contract(string field, string json, string expected)
    {
        var result = Assert.Single(Map(With(field, JsonNode.Parse(json))));

        Assert.Null(result.Enrichment);
        Assert.Contains(expected, result.Reason);
    }

    [Theory]
    [InlineData("sourceId")]
    [InlineData("type")]
    [InlineData("schemaVersion")]
    [InlineData("itemKey")]
    [InlineData("operation")]
    [InlineData("references")]
    [InlineData("observedAt")]
    [InlineData("payload")]
    public void Every_field_is_required(string field)
    {
        var item = JsonNode.Parse(Item)!.AsObject();
        item.Remove(field);

        var result = Assert.Single(Map(item.ToJsonString()));

        Assert.Null(result.Enrichment);
        Assert.Contains(field, result.Reason);
    }

    [Fact]
    public void An_item_may_have_no_reference_and_a_close_may_have_no_content()
    {
        var item = JsonNode.Parse(Item)!.AsObject();
        item["operation"] = "Close";
        item["references"] = new JsonArray();
        item["payload"] = null;

        var submission = Assert.Single(Map(item.ToJsonString())).Enrichment!;

        Assert.Equal(EnrichmentOperation.Close, submission.Operation);
        Assert.Empty(submission.References);
        Assert.Equal(JsonValueKind.Null, submission.Payload.ValueKind);
    }

    [Fact]
    public void A_submission_written_in_the_canonical_format_is_read_back()
    {
        var submission = Assert.Single(Map(Item)).Enrichment!;

        var back = Assert.Single(Map(JsonSerializer.Serialize(submission, JsonSerializerOptions.Web))).Enrichment!;

        Assert.Equal(JsonSerializer.Serialize(submission), JsonSerializer.Serialize(back));
    }

    [Fact]
    public void Unreadable_payload_fails_the_batch() =>
        Assert.ThrowsAny<JsonException>(() => Map("{"));

    private static string With(string field, JsonNode? value)
    {
        var item = JsonNode.Parse(Item)!.AsObject();
        item[field] = value;
        return item.ToJsonString();
    }

    private static IReadOnlyList<MappingResult> Map(string payload) =>
        MapperRegistry.Discover().Require(EnrichmentFormats.Json).Map(
            new RawEnvelope(
                "parceiro",
                "batch",
                EnrichmentFormats.Json,
                Encoding.UTF8.GetBytes(payload),
                DateTimeOffset.UnixEpoch,
                null,
                new Dictionary<string, string>()),
            new DateOnly(2026, 12, 22)).ToArray();
}
