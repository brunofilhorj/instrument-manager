using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain;

namespace InstrumentManager.Sources;

/// <summary>
/// Reads the canonical enrichment format, for any source and any type. It checks the shape of the contract only:
/// the payload is validated later, against the schema registered for the type.
/// </summary>
public sealed class EnrichmentMapper : IInstrumentMapper
{
    // Case sensitive and strict about missing fields: a wrong name must not become a silent default.
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public string Format => EnrichmentFormats.Json;

    public IEnumerable<MappingResult> Map(RawEnvelope raw, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(raw);
        using var document = JsonDocument.Parse(raw.Payload);
        var root = document.RootElement;
        return root.ValueKind == JsonValueKind.Array
            ? root.EnumerateArray().Select(item => MapOne(item, raw.SourceId)).ToArray()
            : [MapOne(root, raw.SourceId)];
    }

    private static MappingResult MapOne(JsonElement item, string sourceId)
    {
        try
        {
            var submission = item.Deserialize<EnrichmentSubmission>(Options);
            if (submission is null)
                return Refused("the item must be a JSON object.");

            return Problem(submission, item, sourceId) is { } problem
                ? Refused(problem)
                : MappingResult.Enriched(Normalize(submission, sourceId));
        }
        catch (JsonException exception)
        {
            return Refused(exception.Message);
        }
    }

    private static string? Problem(EnrichmentSubmission submission, JsonElement item, string sourceId)
    {
        // The source of the batch is the one that was authenticated; the item cannot speak for another.
        if (!string.Equals(submission.SourceId.Trim(), sourceId, StringComparison.OrdinalIgnoreCase))
            return $"sourceId '{submission.SourceId}' is not the source of the batch.";
        if (string.IsNullOrWhiteSpace(submission.Type))
            return "type is blank.";
        if (string.IsNullOrWhiteSpace(submission.ItemKey))
            return "itemKey is blank.";
        if (submission.SchemaVersion < 1)
            return "schemaVersion starts at 1.";
        if (!Enum.IsDefined(submission.Operation))
            return $"operation '{submission.Operation}' is unknown.";
        if (submission.Operation is EnrichmentOperation.Upsert && submission.Payload.ValueKind is JsonValueKind.Null)
            return "payload is null in an Upsert.";
        if (!HasOffset(item.GetProperty("observedAt").GetString()!))
            return "observedAt has no UTC offset.";

        return submission.References.Select(ReferenceProblem).FirstOrDefault(problem => problem is not null)
            ?? RepeatedReference(submission.References);
    }

    private static string? ReferenceProblem(EnrichmentReference? reference, int index)
    {
        if (reference is null || string.IsNullOrWhiteSpace(reference.RefId))
            return $"references[{index}] has no refId.";
        if (reference.Identifiers.Count == 0)
            return $"reference '{reference.RefId}' has no identifiers.";

        foreach (var identifier in reference.Identifiers)
        {
            if (identifier is null || !Enum.GetNames<IdentifierType>().Contains(identifier.Type, StringComparer.Ordinal))
                return $"reference '{reference.RefId}' has an unknown identifier type '{identifier?.Type}'.";
            if (string.IsNullOrWhiteSpace(identifier.Value))
                return $"reference '{reference.RefId}' has a blank {identifier.Type}.";
        }

        return null;
    }

    private static string? RepeatedReference(IReadOnlyList<EnrichmentReference> references) =>
        references.GroupBy(reference => reference.RefId.Trim(), StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } repeated
            ? $"refId '{repeated.Key}' is repeated."
            : null;

    /// <summary>Without an offset, the parser would assume the time zone of the host.</summary>
    private static bool HasOffset(string instant)
    {
        var time = instant.IndexOf('T');
        return time > 0 && (instant.EndsWith('Z') || instant.IndexOfAny(['+', '-'], time) > 0);
    }

    private static EnrichmentSubmission Normalize(EnrichmentSubmission submission, string sourceId) =>
        submission with
        {
            SourceId = sourceId,
            Type = submission.Type.Trim(),
            ItemKey = submission.ItemKey.Trim(),
            References = submission.References.Select(reference => reference with
            {
                RefId = reference.RefId.Trim(),
                Identifiers = reference.Identifiers.Select(identifier => identifier with
                {
                    Value = identifier.Value.Trim(),
                    Venue = string.IsNullOrWhiteSpace(identifier.Venue) ? null : identifier.Venue.Trim(),
                }).ToArray(),
            }).ToArray(),

            // The document that owns the element is disposed when the mapping ends.
            Payload = submission.Payload.Clone(),
        };

    private static MappingResult Refused(string problem) =>
        MappingResult.Discarded(MappingDiscard.Unmapped, $"Invalid enrichment item: {problem}");
}
