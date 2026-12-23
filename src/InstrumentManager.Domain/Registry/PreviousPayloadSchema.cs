using System.Text.Json;

namespace InstrumentManager.Domain.Registry;

/// <summary>The schema version still accepted while the producers move to the new one.</summary>
public sealed record PreviousPayloadSchema(int Version, JsonElement PayloadSchema);
