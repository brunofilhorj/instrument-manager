using Avro;

namespace InstrumentManager.Contracts.Avro;

/// <summary>
/// O schema Avro vigente de um evento e o record de Contracts que vai no campo <c>data</c>.
/// </summary>
public sealed record EventSchema(string EventType, Type DataType, RecordSchema Schema);
