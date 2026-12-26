using InstrumentManager.Contracts;
using InstrumentManager.Domain;

namespace InstrumentManager.Normalizer.Identity;

/// <summary>What the source sent and could not be resolved. A reference only has identifiers.</summary>
public sealed record QuarantinedLine(
    IReadOnlyList<NormalizedIdentifier> Identifiers,
    InstrumentKind? Kind = null,
    string? Name = null,
    string? Market = null,
    string? Segment = null)
{
    /// <summary>The mapping did not get to a line.</summary>
    public static QuarantinedLine None { get; } = new([]);

    public static QuarantinedLine Of(IdentityRequest request, IReadOnlyList<NormalizedIdentifier> identifiers)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new(identifiers, request.Kind, request.Name, request.Market, request.Segment);
    }

    internal IdentityParty Describe() => new(
        Name,
        Kind?.ToString(),
        Market,
        Segment,
        CurrentLineId: null,
        Identifiers
            .Select(identifier => new IdentityCode(identifier.Type.ToString(), identifier.Value))
            .Distinct()
            .ToArray());
}
