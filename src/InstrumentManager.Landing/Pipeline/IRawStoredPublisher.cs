using InstrumentManager.Contracts;

namespace InstrumentManager.Landing.Pipeline;

/// <summary>
/// Publica <c>raw.stored</c>. Em dev é um canal em memória; o tópico de produção é im.raw.stored.v1.
/// </summary>
public interface IRawStoredPublisher
{
    Task PublishAsync(EventEnvelope<RawStored> stored, CancellationToken cancellationToken);
}
