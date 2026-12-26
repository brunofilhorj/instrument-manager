using InstrumentManager.Domain;

namespace InstrumentManager.Sources;

/// <summary>What a source said about one instrument.</summary>
/// <param name="Line">The listing the item describes, when the source sends more than one per instrument.</param>
public sealed record InstrumentClaimSet(
    InstrumentKind Kind,
    IReadOnlyList<IdentifierRef> Identifiers,
    IReadOnlyList<Claim> Claims,
    DateTimeOffset ObservedAt,
    NormalizedIssuer? Issuer = null,
    TradingLine? Line = null)
{
    public IReadOnlyList<IdentifierRef> Identifiers { get; } =
        Identifiers ?? throw new ArgumentNullException(nameof(Identifiers));

    public IReadOnlyList<Claim> Claims { get; } =
        Claims ?? throw new ArgumentNullException(nameof(Claims));

    /// <summary>The identifiers for the identity resolution. The security id is valid since the line started trading.</summary>
    public IReadOnlyList<NormalizedIdentifier> NormalizedIdentifiers() =>
        Identifiers
            .Select(identifier => new NormalizedIdentifier(
                identifier.Type,
                identifier.Value,
                null,
                identifier.Venue,
                identifier.Type == IdentifierType.B3_SECURITY_ID ? Line?.TradingStart : null,
                null))
            .ToArray();
}
