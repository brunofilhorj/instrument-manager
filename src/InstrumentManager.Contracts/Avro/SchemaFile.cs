namespace InstrumentManager.Contracts.Avro;

/// <summary>
/// Uma versão do schema de um evento, lida de <c>Schemas/&lt;evento&gt;/v&lt;n&gt;.avsc</c>.
/// </summary>
public sealed record SchemaFile(string EventType, int Version, string Json);
