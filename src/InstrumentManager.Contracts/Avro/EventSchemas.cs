using Avro;

namespace InstrumentManager.Contracts.Avro;

/// <summary>
/// Catálogo dos eventos com schema Avro: o record de cada evento e quais eventos cada tópico carrega.
/// Com o subject por tópico (<c>&lt;tópico&gt;-value</c>), um tópico com vários eventos registra a união dos records;
/// acrescentar um evento ao fim da união é compatível para trás.
/// </summary>
public static class EventSchemas
{
    private static readonly IReadOnlyDictionary<string, Type> DataTypes = new Dictionary<string, Type>
    {
        [EventTypes.InstrumentCandidate] = typeof(InstrumentCandidate),
        [EventTypes.InstrumentCreated] = typeof(InstrumentCreated),
        [EventTypes.InstrumentUpdated] = typeof(InstrumentUpdated),
        [EventTypes.InstrumentStatusChanged] = typeof(InstrumentStatusChanged),
        [EventTypes.InstrumentState] = typeof(InstrumentState),
        [EventTypes.DqConflictDetected] = typeof(DqConflictDetected),
        [EventTypes.DqConflictCleared] = typeof(DqConflictCleared),
        [EventTypes.DqResolved] = typeof(DqResolved),
        [EventTypes.DqShadowDivergenceDetected] = typeof(DqShadowDivergenceDetected),
        [EventTypes.SourceRegistered] = typeof(SourceRegistered),
        [EventTypes.PolicyChanged] = typeof(PolicyChanged),
        [EventTypes.IngestBatchNormalized] = typeof(IngestBatchNormalized),
        [EventTypes.EnrichmentSubmitted] = typeof(EnrichmentSubmission),
        [EventTypes.EnrichmentReceived] = typeof(EnrichmentReceived),
        [EventTypes.EnrichmentApplied] = typeof(EnrichmentApplied),
        [EventTypes.EnrichmentRejected] = typeof(EnrichmentRejected),
    };

    private static readonly IReadOnlyDictionary<string, string[]> EventsByTopic = new Dictionary<string, string[]>
    {
        [Topics.InstrumentCandidate] = [EventTypes.InstrumentCandidate],
        [Topics.InstrumentEvents] =
            [EventTypes.InstrumentCreated, EventTypes.InstrumentUpdated, EventTypes.InstrumentStatusChanged],
        [Topics.InstrumentState] = [EventTypes.InstrumentState],
        [Topics.Dq] =
            [EventTypes.DqConflictDetected, EventTypes.DqResolved, EventTypes.DqShadowDivergenceDetected, EventTypes.DqConflictCleared],
        [Topics.Admin] = [EventTypes.SourceRegistered, EventTypes.PolicyChanged],
        [Topics.Ingest] = [EventTypes.IngestBatchNormalized],
        [Topics.EnrichmentInbound] = [EventTypes.EnrichmentSubmitted],
        [Topics.EnrichmentReceived] = [EventTypes.EnrichmentReceived],
        [Topics.EnrichmentEvents] = [EventTypes.EnrichmentApplied, EventTypes.EnrichmentRejected],
    };

    private static readonly Lazy<IReadOnlyList<EventSchema>> All = new(
        () => DataTypes.Select(entry => new EventSchema(entry.Key, entry.Value, ParseLatest(entry.Key))).ToArray());

    public static IReadOnlyCollection<string> AvroTopics => EventsByTopic.Keys.ToArray();

    /// <summary>The topic that carries the event type.</summary>
    public static string TopicOf(string eventType) =>
        EventsByTopic.SingleOrDefault(entry => entry.Value.Contains(eventType, StringComparer.Ordinal)).Key
        ?? throw new InvalidOperationException($"Evento '{eventType}' não está em nenhum tópico.");

    public static EventSchema ForEventType(string eventType) =>
        All.Value.SingleOrDefault(schema => schema.EventType == eventType)
        ?? throw new InvalidOperationException($"Evento '{eventType}' não tem schema Avro.");

    public static EventSchema ForRecord(RecordSchema record) =>
        All.Value.SingleOrDefault(schema => schema.Schema.Fullname == record.Fullname)
        ?? throw new InvalidOperationException($"Record Avro '{record.Fullname}' não é um evento conhecido.");

    /// <summary>
    /// O schema registrado no subject do tópico: o record do evento, ou a união deles quando o tópico carrega vários.
    /// </summary>
    public static Schema ForTopic(string topic)
    {
        if (!EventsByTopic.TryGetValue(topic, out var eventTypes))
            throw new InvalidOperationException($"Tópico '{topic}' não tem schema Avro.");

        var records = eventTypes.Select(eventType => SchemaFiles.LatestOf(eventType).Json).ToArray();
        return Schema.Parse(records.Length == 1 ? records[0] : $"[{string.Join(',', records)}]");
    }

    private static RecordSchema ParseLatest(string eventType) =>
        (RecordSchema)Schema.Parse(SchemaFiles.LatestOf(eventType).Json);
}
