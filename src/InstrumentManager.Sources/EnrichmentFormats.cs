using System.Text.Json;
using InstrumentManager.Contracts;

namespace InstrumentManager.Sources;

public static class EnrichmentFormats
{
    /// <summary>The canonical format: one <c>EnrichmentSubmission</c>, or an array of them, in JSON.</summary>
    public const string Json = "enrichment.v1+json";

    // Case sensitive and strict about missing fields: a wrong name must not become a silent default.
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>One item in the canonical format, as <see cref="EnrichmentMapper"/> reads it.</summary>
    public static byte[] Write(EnrichmentSubmission submission)
    {
        ArgumentNullException.ThrowIfNull(submission);
        return JsonSerializer.SerializeToUtf8Bytes(submission, Options);
    }
}
