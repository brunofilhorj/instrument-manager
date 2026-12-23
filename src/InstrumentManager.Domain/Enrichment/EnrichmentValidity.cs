namespace InstrumentManager.Domain.Enrichment;

public enum EnrichmentValidity
{
    Valid,

    /// <summary>Well formed, but unlikely enough for a person to look at.</summary>
    Suspect,

    /// <summary>Never applied, whatever the policy.</summary>
    Invalid,
}
