using System.Text.Json;
using System.Text.Json.Nodes;
using Avro;
using Avro.Generic;
using Avro.IO;
using InstrumentManager.Contracts.Avro;

namespace InstrumentManager.Contracts.Tests.Avro;

public sealed class AvroRoundTripTests
{
    [Theory]
    [MemberData(nameof(SampleEvents.All), MemberType = typeof(SampleEvents))]
    public void Every_event_round_trips_through_the_schema_of_its_topic(object envelope)
    {
        var roundTrip = typeof(AvroRoundTripTests).GetMethod(nameof(RoundTrip))!.MakeGenericMethod(DataTypeOf(envelope));

        var back = roundTrip.Invoke(null, [envelope]);

        Assert.Equal(JsonSerializer.Serialize(envelope), JsonSerializer.Serialize(back));
    }

    [Fact]
    public void Every_event_with_a_data_type_has_a_schema_and_belongs_to_a_topic()
    {
        var eventsInTopics = EventSchemas.AvroTopics
            .Select(EventSchemas.ForTopic)
            .SelectMany(schema => schema is UnionSchema union ? union.Schemas : [schema])
            .Select(schema => EventSchemas.ForRecord((RecordSchema)schema).EventType)
            .Order(StringComparer.Ordinal);

        Assert.Equal(SchemaFiles.EventTypes(), eventsInTopics);
    }

    [Fact]
    public void Json_values_travel_as_text()
    {
        var created = new EventEnvelope<InstrumentCreated>(
            "evt-1", EventTypes.InstrumentCreated, 1, "instr-1", DateTimeOffset.UnixEpoch, null, null,
            new InstrumentCreated("instr-1", 1, SampleEvents.Cdb));

        var record = AvroEnvelope.ToRecord(created);

        var data = Assert.IsType<GenericRecord>(record["data"]);
        Assert.Equal(SampleEvents.Cdb.GetRawText(), data["register"]);
    }

    [Fact]
    public void Candidate_written_before_mode_was_added_defaults_to_active()
    {
        var previous = JsonNode.Parse(SchemaFiles.LatestOf(EventTypes.InstrumentCandidate).Json)!.AsObject();
        var data = previous["fields"]!.AsArray()
            .Single(node => (string?)node!["name"] == "data")!;
        var candidateFields = data["type"]!["fields"]!.AsArray();
        var claims = candidateFields
            .Single(node => (string?)node!["name"] == "claims")!;
        var claimFields = claims["type"]!["items"]!["fields"]!.AsArray();
        var modeIndex = claimFields.ToList().FindIndex(node => (string?)node!["name"] == "mode");
        Assert.True(modeIndex >= 0);
        claimFields.RemoveAt(modeIndex);

        var envelope = new EventEnvelope<InstrumentCandidate>(
            "evt-candidate",
            EventTypes.InstrumentCandidate,
            1,
            "TICKER:TEST",
            DateTimeOffset.UnixEpoch,
            null,
            null,
            new InstrumentCandidate(
                null,
                "inoa",
                DateTimeOffset.UnixEpoch,
                0,
                [new CandidateClaim("name", JsonSerializer.SerializeToElement("Example"), null, null)],
                []));
        var oldSchemaRecord = (GenericRecord)AvroValues.ToAvro(
            envelope,
            Schema.Parse(previous.ToJsonString()))!;

        var back = AvroEnvelope.FromRecord<InstrumentCandidate>(oldSchemaRecord);

        Assert.Equal("Active", Assert.Single(back.Data.Claims).Mode);
    }

    [Fact]
    public void Conflict_written_before_optional_fields_defaults_category_to_field()
    {
        var versions = SchemaFiles.VersionsOf(EventTypes.DqConflictDetected);
        var writerSchema = Schema.Parse(versions[0].Json);
        var readerSchema = Schema.Parse(versions[^1].Json);

        var envelope = new EventEnvelope<DqConflictDetected>(
            "evt-old",
            EventTypes.DqConflictDetected,
            1,
            "instr-1",
            DateTimeOffset.UnixEpoch,
            null,
            null,
            new DqConflictDetected("instr-1", "name", [], "divergência"));
        var written = (GenericRecord)AvroValues.ToAvro(envelope, writerSchema)!;

        using var stream = new MemoryStream();
        new GenericDatumWriter<object>(writerSchema).Write(written, new BinaryEncoder(stream));
        stream.Position = 0;
        var read = (GenericRecord)new GenericDatumReader<object>(writerSchema, readerSchema)
            .Read(null!, new BinaryDecoder(stream));
        var back = AvroEnvelope.FromRecord<DqConflictDetected>(read);

        Assert.Equal(DqCategory.Field, back.Data.Category);
        Assert.Null(back.Data.Criticality);
        Assert.Null(back.Data.InstrumentKind);
        Assert.Equal("divergência", back.Data.Reason);
    }

    public static EventEnvelope<TData> RoundTrip<TData>(EventEnvelope<TData> envelope)
    {
        var topicSchema = TopicSchemaOf(envelope.Type);
        using var stream = new MemoryStream();
        new GenericDatumWriter<object>(topicSchema).Write(AvroEnvelope.ToRecord(envelope), new BinaryEncoder(stream));

        stream.Position = 0;
        var record = new GenericDatumReader<object>(topicSchema, topicSchema).Read(null!, new BinaryDecoder(stream));
        return AvroEnvelope.FromRecord<TData>((GenericRecord)record);
    }

    private static Schema TopicSchemaOf(string eventType) =>
        EventSchemas.AvroTopics
            .Select(EventSchemas.ForTopic)
            .Single(schema => schema is UnionSchema union
                ? union.Schemas.Any(branch => IsRecordOf(branch, eventType))
                : IsRecordOf(schema, eventType));

    private static bool IsRecordOf(Schema schema, string eventType) =>
        EventSchemas.ForRecord((RecordSchema)schema).EventType == eventType;

    private static Type DataTypeOf(object envelope) => envelope.GetType().GetGenericArguments().Single();
}
