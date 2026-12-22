using InstrumentManager.Contracts;

namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Who has to approve the items of an enrichment type, by source and class. Keyed by the type in the Registry.
/// </summary>
public sealed record EnrichmentPolicy
{
    public EnrichmentPolicy(string type, IReadOnlyList<EnrichmentRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (rules.Any(rule => rule is null))
            throw new ArgumentException("Null rule.", nameof(rules));

        Type = Guard.NotBlank(type, nameof(type));
        Rules = rules;
    }

    public string Type { get; }

    public IReadOnlyList<EnrichmentRule> Rules { get; }

    /// <summary>
    /// The most specific rule decides; a tie goes to the most restrictive. An item about several classes takes the most
    /// restrictive decision among them, and an item without instruments only matches rules for every class.
    /// </summary>
    public ApprovalMode ApprovalFor(string sourceId, IReadOnlyCollection<InstrumentKind> kinds, EnrichmentOperation operation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentNullException.ThrowIfNull(kinds);
        return kinds.Count == 0
            ? ApprovalFor(sourceId, kind: null, operation)
            : kinds.Max(kind => ApprovalFor(sourceId, kind, operation));
    }

    /// <summary>The decision when no rule, or no policy, covers the item.</summary>
    public static ApprovalMode WithoutRule(EnrichmentOperation operation) =>
        operation is EnrichmentOperation.Close ? ApprovalMode.Automatic : ApprovalMode.Manual;

    private ApprovalMode ApprovalFor(string sourceId, InstrumentKind? kind, EnrichmentOperation operation)
    {
        var mostSpecific = Rules
            .Where(rule => rule.Covers(sourceId, kind))
            .GroupBy(rule => rule.Specificity)
            .MaxBy(group => group.Key);
        return mostSpecific is null
            ? WithoutRule(operation)
            : mostSpecific.Max(rule => operation is EnrichmentOperation.Close ? rule.CloseApproval : rule.Approval);
    }
}
