namespace InstrumentManager.Contracts;

public sealed record RawStored(
    string SourceId,
    string BatchId,
    string ObjectUri,
    string Hash,
    long Size,
    string Format);
