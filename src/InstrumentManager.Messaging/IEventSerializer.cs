using InstrumentManager.Contracts;

namespace InstrumentManager.Messaging;

/// <summary>
/// Converte o envelope em bytes para o Kafka e de volta. O tópico entra porque o formato pode depender dele
/// (no Avro, o subject do Schema Registry é <c>&lt;tópico&gt;-value</c>).
/// </summary>
public interface IEventSerializer<TData>
{
    Task<byte[]> SerializeAsync(EventEnvelope<TData> envelope, string topic);

    Task<EventEnvelope<TData>> DeserializeAsync(byte[] payload, string topic);
}
