using Avro.Generic;

namespace InstrumentManager.Contracts.Avro;

/// <summary>
/// <see cref="EventEnvelope{T}"/> ↔ record Avro do evento: os campos do envelope e o record de Contracts em <c>data</c>.
/// O evento é escolhido pelo <see cref="EventEnvelope{T}.Type"/> na ida e pelo nome do record na volta,
/// então o mesmo código atende um tópico com vários eventos.
/// </summary>
public static class AvroEnvelope
{
    private const string DataField = "data";

    public static GenericRecord ToRecord<TData>(EventEnvelope<TData> envelope) =>
        (GenericRecord)AvroValues.ToAvro(envelope, EventSchemas.ForEventType(envelope.Type).Schema)!;

    public static EventEnvelope<TData> FromRecord<TData>(GenericRecord record)
    {
        var dataType = EventSchemas.ForRecord(record.Schema).DataType;
        var data = AvroValues.FromAvro(record[DataField], dataType);
        if (data is not TData typed)
            throw new InvalidOperationException($"Record {record.Schema.Fullname} não é um {typeof(TData).Name}.");

        return new EventEnvelope<TData>(
            Field<string>(record, "eventId"),
            Field<string>(record, "type"),
            Field<int>(record, "schemaVersion"),
            Field<string>(record, "subject"),
            Field<DateTimeOffset>(record, "occurredAt"),
            Field<string?>(record, "correlationId"),
            Field<string?>(record, "causationId"),
            typed);
    }

    private static T Field<T>(GenericRecord record, string name) =>
        (T)AvroValues.FromAvro(record[name], typeof(T))!;
}
