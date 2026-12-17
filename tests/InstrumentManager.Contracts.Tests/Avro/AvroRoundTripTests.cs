using System.Text.Json;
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
