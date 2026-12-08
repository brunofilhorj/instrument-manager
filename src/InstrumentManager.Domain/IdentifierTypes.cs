namespace InstrumentManager.Domain;

public static class IdentifierTypes
{
    public static IdentifierScope Scope(IdentifierType type) => type switch
    {
        IdentifierType.B3_SECURITY_ID => IdentifierScope.Global,
        IdentifierType.CETIP_CODE => IdentifierScope.Global,
        IdentifierType.SELIC_CODE => IdentifierScope.Global,
        IdentifierType.CVM_CNPJ_SUBCLASS => IdentifierScope.Global,
        IdentifierType.ANBIMA_CODE => IdentifierScope.Global,
        IdentifierType.TICKER => IdentifierScope.Global,
        IdentifierType.SYNTHETIC_HASH => IdentifierScope.Global,
        IdentifierType.ISIN => IdentifierScope.Paper,
        IdentifierType.VENDOR_ID => IdentifierScope.Source,
        IdentifierType.INTERNAL_CODE => IdentifierScope.Source,
        IdentifierType.BBG_TICKER => IdentifierScope.Source,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Tipo de identificador sem escopo."),
    };

    public static IReadOnlyList<IdentifierType> WithScope(IdentifierScope scope) =>
        Enum.GetValues<IdentifierType>().Where(type => Scope(type) == scope).ToArray();
}
