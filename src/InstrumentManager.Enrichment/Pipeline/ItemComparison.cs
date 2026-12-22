using System.Security.Cryptography;
using System.Text.Json;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Sdk.Enrichers;

namespace InstrumentManager.Enrichment.Pipeline;

/// <summary>How a new item relates to the ones already known for its key. Pure.</summary>
public static class ItemComparison
{
    public enum Repeats
    {
        Nothing,

        /// <summary>Same content as the one in effect: only its date is renewed.</summary>
        Applied,

        /// <summary>Same content as the one that waits for approval.</summary>
        Pending,

        /// <summary>Same content as the last one a person refused, which stays refused.</summary>
        Declined,
    }

    /// <summary>In a series each observation is a fact of its own, even with the same content.</summary>
    public static Repeats Compare(EnrichmentShape shape, string contentHash, KeyHistory history)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (shape is EnrichmentShape.Series)
            return Repeats.Nothing;
        if (history.Applied?.ContentHash == contentHash)
            return Repeats.Applied;
        if (history.Pending?.ContentHash == contentHash)
            return Repeats.Pending;
        return history.Declined?.ContentHash == contentHash ? Repeats.Declined : Repeats.Nothing;
    }

    /// <summary>The reason to refuse an item older than what is known. A series takes any order.</summary>
    public static string? OutOfOrder(EnrichmentShape shape, EnrichmentItem item, KeyHistory history)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(history);
        if (shape is EnrichmentShape.Series)
            return null;

        var newest = new[] { history.Applied, history.Pending }
            .OfType<StoredItem>()
            .Select(stored => (DateTimeOffset?)stored.Item.ObservedAt)
            .Max();
        return item.ObservedAt < newest ? $"OutOfOrder: já existe conteúdo mais novo, de {newest:O}." : null;
    }

    /// <summary>
    /// Hash of what the item says: operation, schema version, instruments and content. The order of the properties
    /// does not matter; the date of the observation is left out.
    /// </summary>
    public static string ContentHash(EnrichmentItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue(item.Operation.ToString());
            writer.WriteNumberValue(item.SchemaVersion);
            foreach (var reference in item.References.OrderBy(reference => reference.RefId, StringComparer.Ordinal))
            {
                writer.WriteStringValue(reference.RefId);
                writer.WriteStringValue(reference.InstrumentId);
            }

            WriteSorted(writer, item.Payload);
            writer.WriteEndArray();
        }

        return Convert.ToHexStringLower(SHA256.HashData(buffer.ToArray()));
    }

    private static void WriteSorted(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteSorted(writer, property.Value);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var entry in element.EnumerateArray())
                    WriteSorted(writer, entry);
                writer.WriteEndArray();
                break;
            case JsonValueKind.Undefined:
                writer.WriteNullValue();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }
}
