using System.Collections.Concurrent;
using Avro.Generic;
using Confluent.Kafka;
using Confluent.SchemaRegistry;
using Confluent.SchemaRegistry.Serdes;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;

namespace InstrumentManager.Messaging;

/// <summary>
/// Envelope em Avro no formato do Confluent (byte mágico + id do schema), pelo <c>Confluent.SchemaRegistry.Serdes.Avro</c>.
/// No primeiro uso de um tópico, registra o schema dele e passa a escrever sempre com esse id; quem lê
/// busca o schema de escrita pelo id da mensagem.
/// </summary>
public sealed class AvroEventSerializer<TData>(ISchemaRegistryClient registry) : IEventSerializer<TData>
{
    private readonly ConcurrentDictionary<string, AvroSerializer<GenericRecord>> _serializers = new();
    private readonly AvroDeserializer<GenericRecord> _deserializer = new(registry);

    public async Task<byte[]> SerializeAsync(EventEnvelope<TData> envelope, string topic)
    {
        var serializer = await SerializerForAsync(topic);
        return await serializer.SerializeAsync(AvroEnvelope.ToRecord(envelope), ValueContext(topic));
    }

    public async Task<EventEnvelope<TData>> DeserializeAsync(byte[] payload, string topic)
    {
        var record = await _deserializer.DeserializeAsync(payload, isNull: false, ValueContext(topic));
        return AvroEnvelope.FromRecord<TData>(record);
    }

    private async Task<AvroSerializer<GenericRecord>> SerializerForAsync(string topic)
    {
        if (_serializers.TryGetValue(topic, out var serializer))
            return serializer;

        var schemaId = await TopicSchemaRegistration.RegisterAsync(registry, topic);
        return _serializers.GetOrAdd(topic, _ => new AvroSerializer<GenericRecord>(
            registry,
            new AvroSerializerConfig { AutoRegisterSchemas = false, UseSchemaId = schemaId }));
    }

    private static SerializationContext ValueContext(string topic) => new(MessageComponentType.Value, topic);
}
