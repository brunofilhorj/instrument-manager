using System.Security.Cryptography;
using System.Text;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// EventId determinístico de <c>instrument.candidate</c>: UUID v5 (RFC 9562) do lote e do subject.
/// Normalizar o mesmo lote outra vez gera o mesmo id, e a inbox descarta a repetição.
/// </summary>
public static class CandidateEventId
{
    // Namespace fixo dos candidates. Trocar o valor muda todos os ids e quebra a deduplicação.
    private static readonly Guid Namespace = new("0193c6a2-5d1e-7b4f-9a20-6e3f1c8d2b57");

    private const byte Version5 = 0x50;
    private const byte Rfc4122Variant = 0x80;

    public static string For(string batchId, string subject)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchId);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        // A quebra de linha separa os dois valores: ("a", "b\nc") e ("a\nb", "c") não colidem
        // porque nenhum batchId ou subject válido contém quebra de linha.
        var name = Encoding.UTF8.GetBytes($"{batchId}\n{subject}");
        var input = new byte[16 + name.Length];
        Namespace.TryWriteBytes(input, bigEndian: true, out _);
        name.CopyTo(input, 16);

        // SHA-1 é o que o UUID v5 define; aqui ele só deriva um id estável, não protege nada.
        var hash = SHA1.HashData(input);
        hash[6] = (byte)((hash[6] & 0x0F) | Version5);
        hash[8] = (byte)((hash[8] & 0x3F) | Rfc4122Variant);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true).ToString();
    }
}
