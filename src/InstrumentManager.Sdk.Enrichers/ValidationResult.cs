using InstrumentManager.Domain.Enrichment;

namespace InstrumentManager.Sdk.Enrichers;

public sealed record ValidationResult
{
    private ValidationResult(EnrichmentValidity validity, IReadOnlyList<string> reasons)
    {
        Validity = validity;
        Reasons = reasons;
    }

    public EnrichmentValidity Validity { get; }

    /// <summary>Shown to the curator and to the source. Empty only when the item is valid.</summary>
    public IReadOnlyList<string> Reasons { get; }

    public static ValidationResult Valid { get; } = new(EnrichmentValidity.Valid, []);

    /// <summary>Well formed, but a person should look at it.</summary>
    public static ValidationResult Suspect(params IReadOnlyList<string> reasons) => new(EnrichmentValidity.Suspect, WithReason(reasons));

    public static ValidationResult Invalid(params IReadOnlyList<string> reasons) => new(EnrichmentValidity.Invalid, WithReason(reasons));

    private static IReadOnlyList<string> WithReason(IReadOnlyList<string> reasons) =>
        reasons.Count > 0 && !reasons.Any(string.IsNullOrWhiteSpace)
            ? reasons
            : throw new ArgumentException("An item that is not valid needs a reason.", nameof(reasons));
}
