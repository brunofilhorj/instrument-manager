using System.Text.Json;

namespace InstrumentManager.Contracts;

public sealed record InstrumentCreated(
    string InstrumentId,
    long Version,
    JsonElement Register);
