using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Quality.Issues;

/// <summary>Issue de curadoria aberta a partir de um conflito. Uma aberta por instrumento e caminho.</summary>
public sealed record Issue(
    Guid IssueId,
    string InstrumentId,
    string Path,
    DqCategory Category,
    IssueStatus Status,
    Criticality? Criticality,
    string? InstrumentKind,
    string Reason,
    IReadOnlyList<DisputedClaim> Claims,
    string? Assignee,
    DateTimeOffset OpenedAt,
    DateTimeOffset UpdatedAt,
    string CauseEventId,
    string? CorrelationId,
    string? DecidedBy,
    string? Decision,
    string? WinningClaimId,
    JsonElement? DecisionValue,
    DateOnly? ValidTo,
    string? TargetInstrumentId,
    EscalationStage? SlaStage,
    string? InstrumentName = null,
    string? EnrichmentItemId = null,
    string? DecisionReason = null,
    bool CanCreateInstrument = false,
    JsonElement? Incoming = null,
    string? QuarantineId = null);

/// <summary>Quem fez o quê na issue, na ordem em que aconteceu.</summary>
public sealed record IssueEvent(
    long IssueEventId,
    Guid IssueId,
    string? EventId,
    string Action,
    string Actor,
    DateTimeOffset RecordedAt);

public sealed record IssueDetail(Issue Issue, IReadOnlyList<IssueEvent> Events);

public sealed record IssueFilter(
    IssueStatus? Status,
    DqCategory? Category,
    Criticality? Criticality,
    string? InstrumentId,
    string? Path,
    string? Assignee);
