using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Tests.Registry;

public sealed class EnrichmentTypeTests
{
    private const string Schema = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "type": "object",
          "required": ["score"],
          "additionalProperties": false,
          "properties": {
            "score": { "type": "number", "exclusiveMinimum": 0 },
            "legs": { "type": "array", "items": { "$ref": "#/$defs/leg" } }
          },
          "$defs": { "leg": { "type": "object", "required": ["ref"], "properties": { "ref": { "type": "string" } } } }
        }
        """;

    [Theory]
    [InlineData("""{"score":1,"legs":[{"ref":"a"}]}""")]
    [InlineData("""{}""", "/score")]
    [InlineData("""{"score":-1}""", "/score")]
    [InlineData("""{"score":1,"extra":true}""", "/extra")]
    [InlineData("""{"score":1,"legs":[{"ref":"a"},{"ref":2}]}""", "/legs/1/ref")]
    [InlineData("""{"score":"x","legs":[{}],"extra":1}""", "/score", "/legs/0/ref", "/extra")]
    [InlineData("[]", "/")]
    [InlineData("null", "/")]
    public void Content_is_checked_and_each_problem_has_its_path(string payload, params string[] paths)
    {
        var problems = Type(Schema).SchemaOf(1)!.Check(Json(payload));

        Assert.Equal(paths.Order(), problems.Select(problem => problem.Split(": ")[0]).Distinct().Order());
        Assert.All(problems, problem => Assert.True(problem.Split(": ", 2)[1].Length > 5, problem));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("true")]
    [InlineData("""{"type":"banana"}""")]
    [InlineData("""{"type":"string","pattern":"("}""")]
    [InlineData("""{"$ref":"https://json.schemastore.org/package.json"}""")]
    [InlineData("""{"$ref":"file:///etc/hosts"}""")]
    [InlineData("""{"$ref":"#/$defs/missing"}""")]
    [InlineData("""{"$schema":"http://json-schema.org/draft-07/schema#","type":"object"}""")]
    public void A_bad_schema_is_refused(string schema) => Assert.Throws<ArgumentException>(() => Type(schema));

    [Fact]
    public void Two_schemas_with_the_same_id_do_not_mix()
    {
        var text = Type("""{"$id":"urn:same","type":"string"}""").SchemaOf(1)!;
        var number = Type("""{"$id":"urn:same","type":"number"}""").SchemaOf(1)!;

        Assert.Empty(text.Check(Json("\"a\"")));
        Assert.Empty(number.Check(Json("1")));
        Assert.NotEmpty(number.Check(Json("\"a\"")));
    }

    [Fact]
    public void The_previous_version_is_accepted_until_it_is_removed()
    {
        var type = Type("""{"type":"number"}""", version: 2, new PreviousPayloadSchema(1, Json("""{"type":"string"}""")));

        Assert.Empty(type.SchemaOf(1)!.Check(Json("\"a\"")));
        Assert.Empty(type.SchemaOf(2)!.Check(Json("1")));
        Assert.Null(type.SchemaOf(3));
        Assert.Null(Type("""{"type":"number"}""", version: 2).SchemaOf(1));
        Assert.Throws<ArgumentException>(() => Type("{}", version: 1, new PreviousPayloadSchema(1, Json("{}"))));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a,b")]
    [InlineData("a:b")]
    [InlineData("a b")]
    [InlineData("1a")]
    [InlineData("a\n")]
    public void The_name_must_fit_a_key_and_a_list(string name) =>
        Assert.Throws<ArgumentException>(() => new EnrichmentType(
            name, 1, Json("{}"), EnrichmentShape.State, EnrichmentDestination.Facet, Criticality.Normal, []));

    [Fact]
    public void The_seed_only_has_the_instrument_attributes()
    {
        var type = Assert.Single(RegistryDefaults.EnrichmentTypes);

        Assert.Equal("instrumentAttributes", type.Name);
        Assert.Empty(type.SchemaOf(1)!.Check(Json("""{"issuer.cnpj":"11222333000181"}""")));
        Assert.NotEmpty(type.SchemaOf(1)!.Check(Json("{}")));
    }

    private static EnrichmentType Type(string schema, int version = 1, PreviousPayloadSchema? previous = null) =>
        new("analysis", version, Json(schema), EnrichmentShape.State, EnrichmentDestination.Facet, Criticality.Normal, ["internal"], previous);

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
