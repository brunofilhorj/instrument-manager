using InstrumentManager.Admin.Api.Registry;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Integration.Tests.Registry;

/// <summary>What the Registry accepts as an enrichment type, a policy and a target of enrichment.</summary>
public sealed class EnrichmentContentTests
{
    private const string Type = """
        {"name":"analysis","version":1,"payloadSchema":{"type":"object"},"shape":"State","destination":"Facet","criticality":"Normal","audiences":["internal"]}
        """;

    private const string Policy = """
        {"type":"analysis","rules":[{"sources":[],"kinds":["Equity"],"approval":"ManualOnException"}]}
        """;

    [Fact]
    public void Accepts_a_type_and_a_policy_whose_close_needs_no_approval_by_default()
    {
        Assert.Null(RegistryContentJson.Validate(RegistryItemKind.EnrichmentType, "analysis", Type));
        Assert.Null(RegistryContentJson.Validate(RegistryItemKind.EnrichmentPolicy, "analysis", Policy));
        var policy = System.Text.Json.JsonSerializer.Deserialize<EnrichmentPolicy>(Policy, RegistryContentJson.Options)!;
        Assert.Equal((ApprovalMode.ManualOnException, ApprovalMode.Automatic), (policy.Rules[0].Approval, policy.Rules[0].CloseApproval));
    }

    [Fact]
    public void A_type_survives_the_round_trip_with_its_previous_schema()
    {
        var type = new EnrichmentType(
            "analysis", 2, RegistryDefaults.InstrumentAttributes.PayloadSchema, EnrichmentShape.Series, EnrichmentDestination.Facet,
            Contracts.Criticality.Low, [], new PreviousPayloadSchema(1, RegistryDefaults.InstrumentAttributes.PayloadSchema));

        var json = RegistryContentJson.Serialize(type);

        Assert.Null(RegistryContentJson.Validate(RegistryItemKind.EnrichmentType, "analysis", json));
        Assert.Equal(json, RegistryContentJson.Serialize(
            System.Text.Json.JsonSerializer.Deserialize<EnrichmentType>(json, RegistryContentJson.Options)));
    }

    [Theory]
    [InlineData(RegistryItemKind.EnrichmentType, "other", Type, "")]
    [InlineData(RegistryItemKind.EnrichmentPolicy, "other", Policy, "")]
    [InlineData(RegistryItemKind.EnrichmentType, "analysis", Type, "\"shape\":\"State\",")]
    [InlineData(RegistryItemKind.EnrichmentType, "analysis", Type, "\"destination\":\"Facet\",")]
    [InlineData(RegistryItemKind.EnrichmentType, "analysis", Type, "\"payloadSchema\":{\"type\":\"object\"},")]
    [InlineData(RegistryItemKind.EnrichmentPolicy, "analysis", Policy, ",\"approval\":\"ManualOnException\"")]
    public void Refuses_a_key_of_another_item_and_a_missing_field(RegistryItemKind kind, string key, string content, string removed) =>
        Assert.NotNull(RegistryContentJson.Validate(kind, key, removed.Length == 0 ? content : content.Replace(removed, "")));

    [Fact]
    public void Refuses_a_target_without_mode_instead_of_reading_it_as_active() =>
        Assert.NotNull(RegistryContentJson.Validate(
            RegistryItemKind.SourceProfile,
            "nova",
            """{"sourceId":"nova","canCreateInstruments":false,"targets":[{"kinds":[],"pathPrefixes":[]}]}"""));

    [Fact]
    public void Refuses_a_schema_that_reads_from_outside() =>
        Assert.NotNull(RegistryContentJson.Validate(
            RegistryItemKind.EnrichmentType,
            "analysis",
            Type.Replace("{\"type\":\"object\"}", "{\"$ref\":\"https://example.com/schema.json\"}")));
}
