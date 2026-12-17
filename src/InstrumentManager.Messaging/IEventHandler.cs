using InstrumentManager.Contracts;

namespace InstrumentManager.Messaging;

/// <summary>
/// Processa um evento consumido. A entrega é ao menos uma vez: o handler deduplica por <see cref="EventEnvelope{T}.EventId"/>.
/// Exceção é falha: o consumidor tenta de novo e, esgotadas as tentativas, desvia a mensagem para a DLQ.
/// </summary>
public interface IEventHandler<TData>
{
    Task HandleAsync(EventEnvelope<TData> envelope, CancellationToken cancellationToken);
}
