namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// De onde o Master lê <c>instrument.candidate</c> (<c>Master:CandidateTransport</c>). Acompanha o
/// <c>Normalizer:CandidateTransport</c> do mesmo ambiente.
/// </summary>
public enum MasterCandidateTransport
{
    /// <summary>Tabela <c>candidate_inbox</c>, drenada pelo <see cref="MasterWorker"/>. É o padrão.</summary>
    Inbox,

    /// <summary>Tópico <c>im.instrument.candidate.v1</c>, consumido com retentativa e DLQ.</summary>
    Kafka,
}
