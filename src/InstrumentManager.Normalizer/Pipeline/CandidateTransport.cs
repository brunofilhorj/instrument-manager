namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// Por onde o Normalizer entrega <c>instrument.candidate</c> (<c>Normalizer:CandidateTransport</c>).
/// </summary>
public enum CandidateTransport
{
    /// <summary>Tabela <c>candidate_inbox</c>; o Master lê em outro processo. É o padrão.</summary>
    Inbox,

    /// <summary>Tópico <c>im.instrument.candidate.v1</c>, em Avro; o Master consome com <c>Master:CandidateTransport = Kafka</c>.</summary>
    Kafka,

    /// <summary>Canal em memória, para testes que leem o candidate no mesmo processo.</summary>
    Memory,
}
