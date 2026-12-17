using System.Text.Json.Serialization;

namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Como a fonte participa de um alvo: Active entra na survivorship, Shadow só é comparada
/// e Off é descartada no Normalizer (o bruto continua no Landing).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<SourceMode>))]
public enum SourceMode
{
    Active,
    Shadow,
    Off,
}
