using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Registry.Client;

/// <summary>
/// Os itens do Registry com os padrões do código (<see cref="RegistryDefaults"/>), que reproduzem a Fase 0.
/// </summary>
public static class RegistryItems
{
    public static RegistryItem<FieldPolicySet> FieldPolicySet { get; } =
        new(RegistryItemKey.ForPolicy(nameof(Domain.Registry.FieldPolicySet)), RegistryDefaults.FieldPolicySet);

    public static RegistryItem<CurationSla> CurationSla { get; } =
        new(RegistryItemKey.ForPolicy(nameof(Domain.Registry.CurationSla)), RegistryDefaults.CurationSla);

    public static RegistryItem<RetentionPolicy> RetentionPolicy { get; } =
        new(RegistryItemKey.ForPolicy(nameof(Domain.Registry.RetentionPolicy)), RegistryDefaults.RetentionPolicy);

    public static RegistryItem<SourceProfile> InoaProfile { get; } = SourceProfile(RegistryDefaults.InoaProfile);

    /// <summary>Perfil de uma fonte; o padrão do código diz o que vale sem o Registry e dá a chave (o <c>SourceId</c>).</summary>
    public static RegistryItem<SourceProfile> SourceProfile(SourceProfile codeDefault)
    {
        ArgumentNullException.ThrowIfNull(codeDefault);
        return new(RegistryItemKey.ForSourceProfile(codeDefault.SourceId), codeDefault);
    }
}
