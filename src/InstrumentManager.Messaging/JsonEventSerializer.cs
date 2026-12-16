using System.Text.Json;
using InstrumentManager.Contracts;

namespace InstrumentManager.Messaging;

/// <summary>
/// Envelope inteiro em JSON. É o formato padrão até os contratos Avro estarem registrados.
/// </summary>
public sealed class JsonEventSerializer<TData> : IEventSerializer<TData>
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public Task<byte[]> SerializeAsync(EventEnvelope<TData> envelope, string topic) =>
        Task.FromResult(JsonSerializer.SerializeToUtf8Bytes(envelope, Options));

    public Task<EventEnvelope<TData>> DeserializeAsync(byte[] payload, string topic) =>
        Task.FromResult(
            JsonSerializer.Deserialize<EventEnvelope<TData>>(payload, Options)
            ?? throw new JsonException($"Mensagem vazia no tópico {topic}."));
}
