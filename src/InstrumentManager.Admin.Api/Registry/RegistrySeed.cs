using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Admin.Api.Registry;

/// <summary>
/// Carga inicial do Registry a partir dos padrões do código (<see cref="RegistryDefaults"/>), para que a
/// configuração ativa comece igual à da Fase 0 e o fallback dos hosts nunca divirja do Registry recém-criado.
/// </summary>
public static class RegistrySeed
{
    public const string Reason = "Carga inicial com os padrões do código.";

    public static IReadOnlyList<RegistrySeedItem> FromDefaults(string? environmentName = null) =>
    [
        .. RegistryDefaults.SourceProfiles(environmentName).Select(profile =>
            new RegistrySeedItem(RegistryItemKind.SourceProfile, profile.SourceId, RegistryContentJson.Serialize(profile))),
        new(RegistryItemKind.FieldPolicySet, RegistryKeys.Default, RegistryContentJson.Serialize(RegistryDefaults.FieldPolicySet)),
        new(RegistryItemKind.CurationSla, RegistryKeys.Default, RegistryContentJson.Serialize(RegistryDefaults.CurationSla)),
        new(RegistryItemKind.RetentionPolicy, RegistryKeys.Default, RegistryContentJson.Serialize(RegistryDefaults.RetentionPolicy)),
    ];
}
