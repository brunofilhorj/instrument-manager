using System.Buffers.Binary;
using System.Text.Json;
using Confluent.SchemaRegistry;
using InstrumentManager.Contracts;
using InstrumentManager.Messaging;

namespace InstrumentManager.Integration.Tests.Messaging;

[Collection(KafkaCollection.Name)]
public sealed class AvroEventSerializerTests(KafkaFixture kafka)
{
    private const byte ConfluentMagicByte = 0;
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Candidate_from_the_cdb_sample_round_trips_with_the_schema_registered_in_the_registry()
    {
        using var registry = kafka.CreateSchemaRegistryClient();
        var envelope = Envelope(EventTypes.InstrumentCandidate, CdbCandidate());

        var back = await RoundTripAsync(registry, envelope, Topics.InstrumentCandidate);

        Assert.Equal(JsonSerializer.Serialize(envelope), JsonSerializer.Serialize(back));
    }

    [Fact]
    public async Task Every_event_of_the_instrument_topic_round_trips_through_one_subject()
    {
        using var registry = kafka.CreateSchemaRegistryClient();
        var register = CdbRegister();
        object[] envelopes =
        [
            Envelope(EventTypes.InstrumentCreated, new InstrumentCreated("instr-cdb", 1, register)),
            Envelope(EventTypes.InstrumentUpdated, new InstrumentUpdated("instr-cdb", 2, ObservedAt,
                [new FieldChange("fixedIncome.indexPercentage", null, register.GetProperty("interestRateAsIndexPercentage"), ResolutionOutcome.Resolved, "inoa")])),
            Envelope(EventTypes.InstrumentStatusChanged, new InstrumentStatusChanged("instr-cdb", "Active", "Matured", new DateOnly(2028, 1, 3))),
        ];

        foreach (var envelope in envelopes)
            Assert.Equal(JsonSerializer.Serialize(envelope), JsonSerializer.Serialize(await RoundTripAsync(registry, envelope, Topics.InstrumentEvents)));

        Assert.Single(await registry.GetSubjectVersionsAsync(TopicSchemaRegistration.SubjectFor(Topics.InstrumentEvents)));
    }

    [Fact]
    public async Task Every_event_of_the_dq_topic_round_trips_through_one_subject()
    {
        using var registry = kafka.CreateSchemaRegistryClient();
        var register = CdbRegister();
        object[] envelopes =
        [
            Envelope(EventTypes.DqConflictDetected, new DqConflictDetected("instr-cdb", "fixedIncome.indexPercentage",
                [new DisputedClaim("claim-1", "inoa", register.GetProperty("interestRateAsIndexPercentage"))], "Divergência.", DqCategory.Field)),
            Envelope(EventTypes.DqResolved, new DqResolved("instr-cdb", "fixedIncome.indexPercentage", "ChooseClaim", "claim-1", "curator", DqCategory.Field)),
        ];

        foreach (var envelope in envelopes)
            Assert.Equal(JsonSerializer.Serialize(envelope), JsonSerializer.Serialize(await RoundTripAsync(registry, envelope, Topics.Dq)));
    }

    [Fact]
    public async Task Every_enrichment_event_round_trips_with_the_schema_of_its_topic()
    {
        using var registry = kafka.CreateSchemaRegistryClient();
        var payload = JsonSerializer.SerializeToElement(new { score = 10.5m });
        (string Topic, object Envelope)[] events =
        [
            (Topics.EnrichmentInbound, Envelope(EventTypes.EnrichmentSubmitted, new EnrichmentSubmission(
                "parceiro", "analysis", 1, "A-1", EnrichmentOperation.Upsert,
                [new EnrichmentReference("main", [new EnrichmentIdentifier("TICKER", "ENBR3")], true)], ObservedAt, payload))),
            (Topics.EnrichmentReceived, Envelope(EventTypes.EnrichmentReceived, new EnrichmentReceived(
                "parceiro", "analysis", 1, "A-1", EnrichmentOperation.Upsert, "Active",
                [new ResolvedReference("main", true, "instr-1", "Equity")], ObservedAt, payload))),
            (Topics.EnrichmentEvents, Envelope(EventTypes.EnrichmentApplied, new EnrichmentApplied(
                "item-1", "parceiro", "analysis", 1, "A-1", EnrichmentOperation.Upsert, ["instr-1"], 1, ObservedAt, []))),
            (Topics.EnrichmentEvents, Envelope(EventTypes.EnrichmentRejected, new EnrichmentRejected(
                "item-2", "parceiro", "analysis", 1, "A-1", EnrichmentOperation.Close, [], ObservedAt, ["motivo"], "curator"))),
        ];

        foreach (var (topic, envelope) in events)
            Assert.Equal(JsonSerializer.Serialize(envelope), JsonSerializer.Serialize(await RoundTripAsync(registry, envelope, topic)));
    }

    [Fact]
    public async Task Payload_uses_the_confluent_wire_format_and_the_subject_is_backward_compatible()
    {
        using var registry = kafka.CreateSchemaRegistryClient();
        var serializer = new AvroEventSerializer<InstrumentCandidate>(registry);

        var payload = await serializer.SerializeAsync(Envelope(EventTypes.InstrumentCandidate, CdbCandidate()), Topics.InstrumentCandidate);

        var subject = TopicSchemaRegistration.SubjectFor(Topics.InstrumentCandidate);
        var registered = await registry.GetLatestSchemaAsync(subject);
        Assert.Equal(ConfluentMagicByte, payload[0]);
        Assert.Equal(registered.Id, BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(1, 4)));
        Assert.Equal(Compatibility.Backward, await registry.GetCompatibilityAsync(subject));
    }

    [Fact]
    public async Task Incompatible_schema_is_refused_with_the_cleanup_instruction()
    {
        const string previous = """{"type":"record","name":"Sample","fields":[{"name":"id","type":"string"}]}""";
        const string changed =
            """{"type":"record","name":"Sample","fields":[{"name":"id","type":"string"},{"name":"category","type":"string"}]}""";
        using var registry = kafka.CreateSchemaRegistryClient();
        var topic = "test.incompatible-" + Guid.CreateVersion7().ToString("n");
        await TopicSchemaRegistration.RegisterAsync(registry, topic, previous);

        var error = await Assert.ThrowsAsync<IncompatibleTopicSchemaException>(
            () => TopicSchemaRegistration.RegisterAsync(registry, topic, changed));

        Assert.Equal(TopicSchemaRegistration.SubjectFor(topic), error.Subject);
        Assert.Contains(error.Subject, error.Message, StringComparison.Ordinal);
        Assert.Contains("docker compose down -v", error.Message, StringComparison.Ordinal);
        Assert.Single(await registry.GetSubjectVersionsAsync(error.Subject));
    }

    private static async Task<object?> RoundTripAsync(ISchemaRegistryClient registry, object envelope, string topic)
    {
        var dataType = envelope.GetType().GetGenericArguments().Single();
        var roundTrip = typeof(AvroEventSerializerTests).GetMethod(nameof(RoundTripTypedAsync))!.MakeGenericMethod(dataType);
        var task = (Task)roundTrip.Invoke(null, [registry, envelope, topic])!;
        await task;
        return task.GetType().GetProperty(nameof(Task<object>.Result))!.GetValue(task);
    }

    public static async Task<EventEnvelope<TData>> RoundTripTypedAsync<TData>(
        ISchemaRegistryClient registry,
        EventEnvelope<TData> envelope,
        string topic)
    {
        var writer = new AvroEventSerializer<TData>(registry);
        var payload = await writer.SerializeAsync(envelope, topic);
        return await new AvroEventSerializer<TData>(registry).DeserializeAsync(payload, topic);
    }

    private static InstrumentCandidate CdbCandidate()
    {
        var claimSet = InoaSamples.Map("cdb-cdbr260086u.json", ObservedAt);
        return new InstrumentCandidate(
            null,
            "inoa",
            ObservedAt,
            1.0,
            claimSet.Claims.Select(claim => new CandidateClaim(claim.Path, claim.Value, claim.ValidFrom, claim.Confidence)).ToArray(),
            claimSet.Identifiers.Select(identifier => new CandidateIdentifier(identifier.Type.ToString(), identifier.Value, "inoa")).ToArray());
    }

    private static JsonElement CdbRegister()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(InoaSamples.PathOf("cdb-cdbr260086u.json")));
        return document.RootElement.Clone();
    }

    private static EventEnvelope<T> Envelope<T>(string type, T data) =>
        new("evt-" + Guid.CreateVersion7().ToString("n"), type, 1, "instr-cdb", ObservedAt, "batch-cdb", null, data);
}
