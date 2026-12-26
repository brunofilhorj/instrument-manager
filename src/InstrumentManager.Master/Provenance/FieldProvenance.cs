namespace InstrumentManager.Master.Provenance;

/// <summary>The values a path had and the claims about it, both newest first.</summary>
/// <param name="History">Resolved values. The one without <c>ValidTo</c> is in force. Empty when nothing was resolved.</param>
/// <param name="Claims">The most recent claims and, whatever their age, those that won a value of <paramref name="History"/>.</param>
/// <param name="ClaimCount">All the claims the caller may see, including the ones left out of <paramref name="Claims"/>.</param>
public sealed record FieldProvenance(
    string Path,
    IReadOnlyList<ResolvedValue> History,
    IReadOnlyList<ClaimEvidence> Claims,
    long ClaimCount);
