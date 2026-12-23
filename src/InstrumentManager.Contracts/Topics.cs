namespace InstrumentManager.Contracts;

public static class Topics
{
    public const string RawReceived = "im.raw.received.v1";
    public const string RawStored = "im.raw.stored.v1";
    public const string InstrumentCandidate = "im.instrument.candidate.v1";
    public const string InstrumentEvents = "im.instrument.events.v1";
    public const string InstrumentState = "im.instrument.state.v1";
    public const string Dq = "im.dq.v1";
    public const string Admin = "im.admin.v1";
    public const string Ingest = "im.ingest.v1";
    public const string EnrichmentInbound = "im.enrichment.inbound.v1";
    public const string EnrichmentReceived = "im.enrichment.received.v1";
    public const string EnrichmentEvents = "im.enrichment.events.v1";
}
