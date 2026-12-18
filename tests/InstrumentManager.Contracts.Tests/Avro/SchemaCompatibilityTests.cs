using System.Text.Json.Nodes;
using Avro;
using InstrumentManager.Contracts.Avro;

namespace InstrumentManager.Contracts.Tests.Avro;

/// <summary>
/// Quebra de contrato falha aqui, antes do deploy: toda versão nova de um schema precisa ler o que as anteriores escreveram
/// (compatibilidade backward, writer antigo e reader novo). O registry repete a verificação no registro.
/// </summary>
public sealed class SchemaCompatibilityTests
{
    public static TheoryData<string> AllEventTypes() => new(SchemaFiles.EventTypes());

    [Theory]
    [MemberData(nameof(AllEventTypes))]
    public void Every_version_reads_what_the_previous_versions_wrote(string eventType)
    {
        var versions = SchemaFiles.VersionsOf(eventType);

        var incompatible =
            from older in versions
            from newer in versions
            where older.Version < newer.Version && !IsBackwardCompatible(older.Json, newer.Json)
            select $"v{newer.Version} não lê v{older.Version}";

        Assert.Empty(incompatible);
    }

    [Fact]
    public void New_required_field_without_default_breaks_compatibility()
    {
        var current = SchemaFiles.LatestOf(EventTypes.InstrumentCreated).Json;
        var broken = WithDataField(current, new JsonObject { ["name"] = "issuerId", ["type"] = "string" });

        Assert.False(IsBackwardCompatible(current, broken));
    }

    [Fact]
    public void New_optional_field_with_default_keeps_compatibility()
    {
        var current = SchemaFiles.LatestOf(EventTypes.InstrumentCreated).Json;
        var evolved = WithDataField(current, new JsonObject
        {
            ["name"] = "issuerId",
            ["type"] = new JsonArray("null", "string"),
            ["default"] = null,
        });

        Assert.True(IsBackwardCompatible(current, evolved));
    }

    [Fact]
    public void Candidate_mode_default_reads_candidates_written_before_the_field_was_added()
    {
        var current = SchemaFiles.LatestOf(EventTypes.InstrumentCandidate).Json;
        var previous = JsonNode.Parse(current)!.AsObject();
        var data = previous["fields"]!.AsArray()
            .Single(node => (string?)node!["name"] == "data")!;
        var candidateFields = data["type"]!["fields"]!.AsArray();
        var claims = candidateFields
            .Single(node => (string?)node!["name"] == "claims")!;
        var claimFields = claims["type"]!["items"]!["fields"]!.AsArray();
        var modeIndex = claimFields.ToList().FindIndex(node => (string?)node!["name"] == "mode");
        Assert.True(modeIndex >= 0);
        claimFields.RemoveAt(modeIndex);

        Assert.True(IsBackwardCompatible(previous.ToJsonString(), current));
    }

    private static bool IsBackwardCompatible(string writerJson, string readerJson) =>
        Schema.Parse(readerJson).CanRead(Schema.Parse(writerJson));

    /// <summary>
    /// Acrescenta um campo ao record <c>data</c>, como faria uma <c>v&lt;n+1&gt;.avsc</c>.
    /// </summary>
    private static string WithDataField(string schemaJson, JsonObject field)
    {
        var schema = JsonNode.Parse(schemaJson)!.AsObject();
        var data = schema["fields"]!.AsArray().Single(node => (string?)node!["name"] == "data")!;
        data["type"]!["fields"]!.AsArray().Add(field);
        return schema.ToJsonString();
    }
}
