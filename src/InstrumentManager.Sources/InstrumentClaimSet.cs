using InstrumentManager.Domain;

namespace InstrumentManager.Sources;

public sealed record InstrumentClaimSet(
    InstrumentKind Kind,
    IReadOnlyList<IdentifierRef> Identifiers,
    IReadOnlyList<Claim> Claims,
    DateTimeOffset ObservedAt,
    IReadOnlyList<PriceObservation>? Prices = null,
    NormalizedIssuer? Issuer = null)
{
    public IReadOnlyList<IdentifierRef> Identifiers { get; } =
        Identifiers ?? throw new ArgumentNullException(nameof(Identifiers));

    public IReadOnlyList<Claim> Claims { get; } =
        Claims ?? throw new ArgumentNullException(nameof(Claims));
}
