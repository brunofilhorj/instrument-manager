using System.Text.Json.Serialization;

namespace InstrumentManager.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<InstrumentKind>))]
public enum InstrumentKind
{
    Equity,
    Unit,
    BDR,
    FII,
    ETF,
    CDB,
    Fund,
}
