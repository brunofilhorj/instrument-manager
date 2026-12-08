namespace InstrumentManager.Sources;

public sealed record RawEnvelope(
    string SourceId,
    string BatchId,
    string Format,
    ReadOnlyMemory<byte> Payload,
    DateTimeOffset ReceivedAt,
    string? ExternalOffset,
    IReadOnlyDictionary<string, string> Headers);
