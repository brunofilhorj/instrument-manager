namespace InstrumentManager.Domain.Registry;

/// <summary>One rule of an <see cref="EnrichmentPolicy"/>. An empty list of sources or classes means all of them.</summary>
public sealed record EnrichmentRule
{
    public EnrichmentRule(
        IReadOnlyList<string> sources,
        IReadOnlyList<InstrumentKind> kinds,
        ApprovalMode approval,
        ApprovalMode closeApproval = ApprovalMode.Automatic)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(kinds);
        if (sources.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Blank source.", nameof(sources));

        Sources = sources;
        Kinds = kinds;
        Approval = Guard.Defined(approval, nameof(approval));
        CloseApproval = Guard.Defined(closeApproval, nameof(closeApproval));
    }

    public IReadOnlyList<string> Sources { get; }

    public IReadOnlyList<InstrumentKind> Kinds { get; }

    public ApprovalMode Approval { get; }

    /// <summary>For an item that is withdrawn: taking data away is the safe side, so it does not wait by default.</summary>
    public ApprovalMode CloseApproval { get; }

    internal bool Covers(string sourceId, InstrumentKind? kind) =>
        (Sources.Count == 0 || Sources.Contains(sourceId, StringComparer.OrdinalIgnoreCase))
        && (Kinds.Count == 0 || (kind is { } known && Kinds.Contains(known)));

    /// <summary>Source and class, then source, then class, then general.</summary>
    internal int Specificity => (Sources.Count > 0 ? 2 : 0) + (Kinds.Count > 0 ? 1 : 0);
}
