namespace InstrumentManager.Contracts;

public static class EventTypes
{
    public const string RawReceived = "raw.received";
    public const string RawStored = "raw.stored";
    public const string InstrumentCandidate = "instrument.candidate";
    public const string InstrumentCreated = "instrument.created";
    public const string InstrumentUpdated = "instrument.updated";
    public const string InstrumentStatusChanged = "instrument.status-changed";
    public const string InstrumentState = "instrument.state";
    public const string DqConflictDetected = "dq.conflict-detected";
    public const string DqConflictCleared = "dq.conflict-cleared";
    public const string DqResolved = "dq.resolved";
    public const string DqShadowDivergenceDetected = "dq.shadow-divergence-detected";
    public const string SourceRegistered = "source.registered";
    public const string PolicyChanged = "policy.changed";
    public const string IngestBatchNormalized = "ingest.batch-normalized";
    public const string EnrichmentSubmitted = "enrichment.submitted";
    public const string EnrichmentReceived = "enrichment.received";
    public const string EnrichmentApplied = "enrichment.applied";
    public const string EnrichmentRejected = "enrichment.rejected";
}
