using System.Security.Cryptography;
using System.Text;

namespace InstrumentManager.Persistence;

public sealed record SchemaMigration(int Version, string Name, string Sql)
{
    /// <summary>SHA-256 do SQL, com fim de linha normalizado para não depender do checkout.</summary>
    public string Checksum { get; } = Convert.ToHexStringLower(
        SHA256.HashData(Encoding.UTF8.GetBytes(Sql.ReplaceLineEndings("\n"))));
}
