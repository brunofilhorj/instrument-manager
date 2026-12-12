using System.Security.Cryptography;

namespace InstrumentManager.Landing.Storage;

/// <summary>
/// SHA-256 em hexadecimal minúsculo. O nome do objeto no Landing é esse hash.
/// </summary>
public static class ContentHash
{
    public static string Sha256Hex(ReadOnlySpan<byte> content) =>
        Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    public static string Normalize(string hash)
    {
        if (string.IsNullOrWhiteSpace(hash))
            throw new ArgumentException("Hash vazio.", nameof(hash));

        var normalized = hash.Trim().ToLowerInvariant();
        if (normalized.Length != 64 || !IsHex(normalized))
            throw new ArgumentException("Hash precisa ser SHA-256 em hexadecimal.", nameof(hash));

        return normalized;
    }

    private static bool IsHex(string value)
    {
        foreach (var character in value)
        {
            if (character is not (>= '0' and <= '9' or >= 'a' and <= 'f'))
                return false;
        }

        return true;
    }
}
