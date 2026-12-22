using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Registry.Client;

/// <summary>
/// Endereço de um item no Registry: o tipo de configuração e a chave, como nas rotas do Admin.Api
/// (<c>/registry/items/{kind}/{key}</c>). O perfil de fonte usa o <c>SourceId</c> como chave; o tipo de enriquecimento
/// e a política dele, o nome do tipo; os demais, <see cref="DefaultKey"/>.
/// </summary>
public sealed record RegistryItemKey(string Kind, string Key)
{
    public const string DefaultKey = "default";

    public static RegistryItemKey ForSourceProfile(string sourceId) => new(nameof(SourceProfile), sourceId);

    public static RegistryItemKey ForPolicy(string kind) => new(kind, DefaultKey);

    public override string ToString() => $"{Kind}/{Key}";
}
