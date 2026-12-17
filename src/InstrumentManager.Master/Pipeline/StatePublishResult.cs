namespace InstrumentManager.Master.Pipeline;

/// <param name="Instruments">Instrumentos publicados (não Pending) encontrados no modelo de leitura.</param>
/// <param name="Enqueued">States gravados agora na outbox. Os demais já estavam lá com a mesma versão.</param>
public sealed record StatePublishResult(int Instruments, int Enqueued);
