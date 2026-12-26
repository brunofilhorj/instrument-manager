namespace InstrumentManager.Contracts;

/// <summary>
/// Reasons in <see cref="SkippedItems.Reason"/>. A string, not an Avro enum, so a new reason does not break
/// consumers that read an older schema.
/// </summary>
public static class IngestSkipReasons
{
    /// <summary>The source profile resolved every claim of the item to Off.</summary>
    public const string ScopeOff = "ScopeOff";

    /// <summary>The mapper does not cover the item's class (derivatives, for example).</summary>
    public const string MapperOutOfScope = "MapperOutOfScope";

    /// <summary>The mapper could not map the item, or the item has data the master cannot accept.</summary>
    public const string Unmapped = "Unmapped";

    /// <summary>The item went to the identity quarantine.</summary>
    public const string Quarantined = "Quarantined";

    /// <summary>The type of the enrichment item is not registered.</summary>
    public const string UnregisteredType = "UnregisteredType";

    /// <summary>A required reference of the enrichment item has no instrument yet.</summary>
    public const string PendingReference = "PendingReference";

    /// <summary>An older line of an instrument whose current line is another. Only its identifiers were kept.</summary>
    public const string SupersededLine = "SupersededLine";

    public const int MaxExamples = 5;
}
