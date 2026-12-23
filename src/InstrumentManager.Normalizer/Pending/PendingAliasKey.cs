using InstrumentManager.Domain;

namespace InstrumentManager.Normalizer.Pending;

/// <summary>The text that links a new alias to the items that wait for it.</summary>
internal static class PendingAliasKey
{
    /// <summary>A vendor id only means something inside its source; the others match whoever brought the alias.</summary>
    public static string Of(NormalizedIdentifier identifier, string sourceId) =>
        identifier.Type == IdentifierType.VENDOR_ID
            ? $"{identifier.Type}|{sourceId}|{identifier.Value}"
            : $"{identifier.Type}|{identifier.Value}";
}
