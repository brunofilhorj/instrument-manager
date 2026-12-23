namespace InstrumentManager.Sources;

/// <summary>
/// Optional capability of a mapper: a hash of the payload without the fields that change every day, so the
/// Landing can tell a cadastral change from a daily refresh. A format without it has no cadastral hash.
/// </summary>
public interface ICadastralFingerprint
{
    /// <summary>Null when the payload cannot be read.</summary>
    string? CadastralHash(ReadOnlyMemory<byte> payload);
}
