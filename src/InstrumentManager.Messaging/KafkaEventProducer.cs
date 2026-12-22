using System.Globalization;
using Confluent.Kafka;
using InstrumentManager.Contracts;

namespace InstrumentManager.Messaging;

/// <summary>
/// Produtor Kafka do envelope: valor pelo <see cref="IEventSerializer{TData}"/> e cabeçalhos do envelope
/// mais o contexto de trace, para o consumidor deduplicar e correlacionar sem abrir o valor.
/// </summary>
public sealed class KafkaEventProducer<TData>(IProducer<string, byte[]> producer, IEventSerializer<TData> serializer)
    : IEventProducer<TData>
{
    public async Task ProduceAsync(
        string topic,
        string key,
        EventEnvelope<TData> envelope,
        CancellationToken cancellationToken)
    {
        using var activity = MessagingTracing.StartProduce(topic, envelope.CorrelationId);
        var message = new Message<string, byte[]>
        {
            Key = key,
            Value = await serializer.SerializeAsync(envelope, topic),
            Headers = EnvelopeHeaders(envelope),
        };
        await producer.ProduceAsync(topic, message, cancellationToken);
        MessagingMetrics.RecordPublished(topic);
    }

    private static Headers EnvelopeHeaders(EventEnvelope<TData> envelope)
    {
        var headers = new Headers();
        headers.AddString(MessageHeaders.EventId, envelope.EventId);
        headers.AddString(MessageHeaders.Type, envelope.Type);
        headers.AddString(MessageHeaders.SchemaVersion, envelope.SchemaVersion.ToString(CultureInfo.InvariantCulture));
        if (envelope.CorrelationId is not null)
            headers.AddString(MessageHeaders.CorrelationId, envelope.CorrelationId);
        MessagingTracing.InjectCurrentContext(headers);
        return headers;
    }
}
