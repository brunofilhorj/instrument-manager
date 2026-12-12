using System.Security.Cryptography;

namespace InstrumentManager.Sources;

public static class PayloadDigest
{
    public static string Sha256Hex(ReadOnlySpan<byte> payload) =>
        Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();

    public static string BatchId(string payloadHash, string? externalOffset)
    {
        if (string.IsNullOrWhiteSpace(payloadHash))
            throw new ArgumentException("Hash do payload vazio.", nameof(payloadHash));

        var hash = payloadHash.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(externalOffset))
            return hash;

        return $"{hash}:{externalOffset.Trim()}";
    }
}
