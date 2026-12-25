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
    LF,
    LCI,
    LCA,
    LCD,
    CRI,
    CRA,
    Debenture,
    GovernmentBond,
    Fund,
}
