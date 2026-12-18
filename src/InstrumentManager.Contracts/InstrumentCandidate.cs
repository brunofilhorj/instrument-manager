using System.Text.Json;

namespace InstrumentManager.Contracts;

public sealed record InstrumentCandidate(
    string? InstrumentId,
    string SourceId,
    DateTimeOffset ObservedAt,
    double MatchScore,
    IReadOnlyList<CandidateClaim> Claims,
    IReadOnlyList<CandidateIdentifier> Identifiers);

public sealed record CandidateClaim(
    string Path,
    JsonElement Value,
    DateTimeOffset? ValidFrom,
    double? Confidence,
    string Mode = "Active");

public sealed record CandidateIdentifier(
    string IdType,
    string IdValue,
    string? SourceSystem);
