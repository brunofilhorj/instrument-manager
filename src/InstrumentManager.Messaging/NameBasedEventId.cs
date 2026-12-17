using System.Security.Cryptography;
using System.Text;

namespace InstrumentManager.Messaging;

/// <summary>
/// EventId determinístico: UUID v5 (RFC 9562) de um nome dentro de um namespace.
/// Gerar o mesmo evento outra vez dá o mesmo id, e quem deduplica por <c>EventId</c> descarta a repetição.
/// </summary>
public static class NameBasedEventId
{
    private const byte Version5 = 0x50;
    private const byte Rfc4122Variant = 0x80;

    public static string Create(Guid @namespace, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var nameBytes = Encoding.UTF8.GetBytes(name);
        var input = new byte[16 + nameBytes.Length];
        @namespace.TryWriteBytes(input, bigEndian: true, out _);
        nameBytes.CopyTo(input, 16);

        // SHA-1 é o que o UUID v5 define; aqui ele só deriva um id estável, não protege nada.
        var hash = SHA1.HashData(input);
        hash[6] = (byte)((hash[6] & 0x0F) | Version5);
        hash[8] = (byte)((hash[8] & 0x3F) | Rfc4122Variant);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true).ToString();
    }
}
