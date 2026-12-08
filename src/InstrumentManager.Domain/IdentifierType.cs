using System.Text.Json.Serialization;

namespace InstrumentManager.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<IdentifierType>))]
public enum IdentifierType
{
    B3_SECURITY_ID,
    CETIP_CODE,
    SELIC_CODE,
    CVM_CNPJ_SUBCLASS,
    ANBIMA_CODE,
    ISIN,
    TICKER,
    VENDOR_ID,
    INTERNAL_CODE,
    BBG_TICKER,
    SYNTHETIC_HASH,
}
