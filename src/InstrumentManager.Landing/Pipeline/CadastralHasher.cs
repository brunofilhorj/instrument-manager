using System.Text.Json;
using InstrumentManager.Sources.Inoa;

namespace InstrumentManager.Landing.Pipeline;

/// <summary>
/// Hash cadastral pelo mapper da fonte. Hoje só o Inoa tem <see cref="InoaNormalizer.CadastralHash"/>;
/// outra fonte, ou payload que não é JSON, fica sem hash.
/// </summary>
public static class CadastralHasher
{
    public static string? TryHash(string sourceId, ReadOnlySpan<byte> payload)
    {
        if (!sourceId.Equals(InoaFileSource.DefaultSourceId, StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            using var document = JsonDocument.Parse(payload.ToArray());
            return InoaNormalizer.CadastralHash(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
