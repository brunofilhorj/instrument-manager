using System.Text.Json;
using System.Text.RegularExpressions;
using Corvus.Text.Json;
using Corvus.Text.Json.Validator;
using CompiledSchema = Corvus.Text.Json.Validator.JsonSchema;
using JsonElement = System.Text.Json.JsonElement;
using JsonValueKind = System.Text.Json.JsonValueKind;

namespace InstrumentManager.Domain.Registry;

/// <summary>
/// A JSON Schema (draft 2020-12) compiled and ready to check content. It never reads files or the network, so a
/// remote <c>$ref</c> is refused here, when the configuration is proposed.
/// </summary>
public sealed class PayloadSchema
{
    private const string Dialect = "https://json-schema.org/draft/2020-12/schema";

    // The message Corvus gives to a parent whose real problem is in a child.
    private const string GenericMessage = "The value was expected to match the subschema.";

    private static readonly CompiledSchema.Options Options = new([], allowFileSystemAndHttpResolution: false);

    // The compiler accepts unknown keyword values ("type": "banana"), which would then refuse every item.
    private static readonly Lazy<CompiledSchema> MetaSchema = new(
        () => CompiledSchema.FromText($$"""{"$ref":"{{Dialect}}"}""", "urn:im:meta-schema", Options));

    private readonly CompiledSchema _compiled;

    private PayloadSchema(CompiledSchema compiled) => _compiled = compiled;

    /// <exception cref="ArgumentException">The schema is not valid.</exception>
    public static PayloadSchema Compile(JsonElement schema)
    {
        if (schema.ValueKind is not JsonValueKind.Object)
            throw new ArgumentException("The payload schema must be a JSON object.", nameof(schema));
        if (schema.TryGetProperty("$schema"u8, out var dialect)
            && (dialect.ValueKind is not JsonValueKind.String || dialect.GetString()!.TrimEnd('#') != Dialect))
        {
            throw new ArgumentException($"The payload schema must use {Dialect}.", nameof(schema));
        }

        var text = schema.GetRawText();
        var problems = Problems(MetaSchema.Value, text);
        if (problems.Count > 0)
            throw new ArgumentException($"Invalid payload schema: {string.Join("; ", problems)}", nameof(schema));

        try
        {
            // The compiler caches by address, so the address has to change with the content.
            return new PayloadSchema(CompiledSchema.FromText(text, $"urn:im:payload-schema:{HashOf(text)}", Options));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The library has its own exception types; for the caller they all mean a bad schema.
            throw new ArgumentException($"Invalid payload schema: {exception.Message}", nameof(schema), exception);
        }
    }

    /// <summary>What is wrong with the content, each problem with its path (JSON Pointer). Empty when it is valid.</summary>
    public IReadOnlyList<string> Check(JsonElement payload)
    {
        try
        {
            return Problems(_compiled, payload.GetRawText());
        }
        catch (RegexMatchTimeoutException)
        {
            return ["A pattern of the schema took too long on this content."];
        }
    }

    private static IReadOnlyList<string> Problems(CompiledSchema schema, string json)
    {
        if (schema.Validate(json))
            return [];

        using var collector = JsonSchemaResultsCollector.Create(JsonSchemaResultsLevel.Detailed, 32);
        schema.Validate(json, collector);
        var failures = new List<(string Path, string Message)>();
        foreach (var result in collector.EnumerateResults())
        {
            if (!result.IsMatch)
                failures.Add((result.GetDocumentEvaluationLocationText(), result.GetMessageText()));
        }

        var specific = failures.Where(failure => failure.Message.Length > 0 && failure.Message != GenericMessage).ToArray();

        // A place that is not allowed at all has no message of its own, only the generic one of its parents.
        var unexplained = failures
            .Where(failure => !failures.Any(other => IsSameOrInside(other.Path, failure.Path) && (other.Path != failure.Path || specific.Contains(other))))
            .Select(failure => (failure.Path, Message: "not allowed by the schema."));
        return specific.Concat(unexplained)
            .Distinct()
            .Select(failure => $"{(failure.Path.Length == 0 ? "/" : failure.Path)}: {failure.Message}")
            .ToArray();
    }

    private static bool IsSameOrInside(string path, string container) =>
        path == container || path.StartsWith(container + "/", StringComparison.Ordinal);

    private static string HashOf(string text) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
}
