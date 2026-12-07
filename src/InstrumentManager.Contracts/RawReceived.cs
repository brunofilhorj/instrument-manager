namespace InstrumentManager.Contracts;

public sealed record RawReceived(
    string SourceId,
    string BatchId,
    string Format,
    string Hash,
    byte[]? Payload,
    string? ClaimCheckUri);
