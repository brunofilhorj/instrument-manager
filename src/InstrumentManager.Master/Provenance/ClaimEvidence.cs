using System.Text.Json;

namespace InstrumentManager.Master.Provenance;

/// <summary>What a source said about a path.</summary>
/// <param name="Mode"><c>Active</c> competes for the value; <c>Shadow</c> is only compared.</param>
/// <param name="BatchId">Landing batch that brought it. Null in a curation decision.</param>
public sealed record ClaimEvidence(
    Guid ClaimId,
    JsonElement Value,
    string SourceId,
    string Mode,
    DateTimeOffset ObservedAt,
    DateTimeOffset RecordedAt,
    DateOnly? ValidFrom,
    DateOnly? ValidTo,
    double Confidence,
    bool Revoked,
    string? BatchId);
