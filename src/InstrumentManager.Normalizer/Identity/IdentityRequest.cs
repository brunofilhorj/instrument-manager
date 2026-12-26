using InstrumentManager.Domain;

namespace InstrumentManager.Normalizer.Identity;

public sealed record IdentityRequest(
    InstrumentKind Kind,
    string Name,
    string Currency,
    string? Subtype,
    string? Isin,
    string? ShareClass,
    Guid? IssuerId,
    string? Segment,
    IReadOnlyList<NormalizedIdentifier> Identifiers,
    string? Market = null)
{
    public string Name { get; } = Blank(Name, nameof(Name));

    public string Currency { get; } = Blank(Currency, nameof(Currency));

    public string? Subtype { get; } = EmptyToNull(Subtype);

    public string? Isin { get; } = EmptyToNull(Isin);

    public string? ShareClass { get; } = EmptyToNull(ShareClass);

    public string? Segment { get; } = EmptyToNull(Segment);

    public string? Market { get; } = EmptyToNull(Market);

    public IReadOnlyList<NormalizedIdentifier> Identifiers { get; } = Identifiers
        ?? throw new ArgumentNullException(nameof(Identifiers));

    private static string Blank(string value, string name) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException($"{name} vazio.", name)
            : value.Trim();

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
