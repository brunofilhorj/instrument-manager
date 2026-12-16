namespace InstrumentManager.Query.Api.Instruments;

/// <summary>
/// Identificador externo de um instrumento.
/// </summary>
public sealed record AliasView(string IdType, string IdValue, string SourceSystem);
