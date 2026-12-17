using InstrumentManager.Contracts;

namespace InstrumentManager.Messaging;

/// <summary>
/// Publica um envelope num tópico. A chave define a partição e, com ela, a ordem por chave.
/// Falha de entrega sobe como exceção: quem chama decide se tenta de novo (a outbox, por exemplo, tenta na próxima volta).
/// </summary>
public interface IEventProducer<TData>
{
    Task ProduceAsync(string topic, string key, EventEnvelope<TData> envelope, CancellationToken cancellationToken);
}
