using System.Text.Json.Serialization;

namespace InstrumentManager.Domain.Registry;

/// <summary>Etapas de escalonamento de uma issue de curadoria, em ordem: aviso, responsável e alerta.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EscalationStage>))]
public enum EscalationStage
{
    Warning,
    Owner,
    Alert,
}
