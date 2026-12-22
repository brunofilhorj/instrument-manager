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

    /// <summary>Os perfis de todas as fontes. O padrão do código traz só os da semente do ambiente.</summary>
    public static RegistryItemSet<SourceProfile> SourceProfiles(string? environmentName) => new(
        nameof(Domain.Registry.SourceProfile),
        RegistryDefaults.SourceProfiles(environmentName).Select(SourceProfile).ToArray());

    /// <summary>Perfil de uma fonte; o padrão do código diz o que vale sem o Registry e dá a chave (o <c>SourceId</c>).</summary>
    public static RegistryItem<SourceProfile> SourceProfile(SourceProfile codeDefault)
    {
        ArgumentNullException.ThrowIfNull(codeDefault);
        return new(RegistryItemKey.ForSourceProfile(codeDefault.SourceId), codeDefault);
    }
}
