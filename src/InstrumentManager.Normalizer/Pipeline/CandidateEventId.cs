using InstrumentManager.Messaging;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// EventId determinístico de <c>instrument.candidate</c>: UUID v5 (RFC 9562) do lote e do subject.
/// Normalizar o mesmo lote outra vez gera o mesmo id, e a inbox descarta a repetição.
/// </summary>
public static class CandidateEventId
{
    // Namespace fixo dos candidates. Trocar o valor muda todos os ids e quebra a deduplicação.
    private static readonly Guid Namespace = new("0193c6a2-5d1e-7b4f-9a20-6e3f1c8d2b57");

    public static string For(string batchId, string subject)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchId);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        // A quebra de linha separa os dois valores: ("a", "b\nc") e ("a\nb", "c") não colidem
        // porque nenhum batchId ou subject válido contém quebra de linha.
        return NameBasedEventId.Create(Namespace, $"{batchId}\n{subject}");
    }
}
