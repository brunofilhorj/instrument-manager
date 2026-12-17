using System.Text.Json;
using InstrumentManager.Admin.Api.Outbox;
using InstrumentManager.Contracts;
using InstrumentManager.Messaging;

namespace InstrumentManager.Admin.Api.Registry;

/// <summary>
/// Evento que anuncia uma versão ativada (requisito 3.3): <c>source.registered</c> para perfil de fonte e
/// <c>policy.changed</c> para os demais tipos, com a configuração completa. A chave é a do item no tópico
/// compactado, então o <c>im.admin.v1</c> guarda a versão vigente de cada item.
/// </summary>
public static class RegistryActivationEvent
{
    public const int SchemaVersion = 1;

    // Namespace fixo do EventId da ativação. Trocar o valor muda todos os ids e quebra a deduplicação.
    private static readonly Guid Namespace = new("71b7d7e0-e9e5-4940-8241-4e29f2bead8e");

    public static OutboxMessage For(RegistryVersion active, DateTimeOffset activatedAt)
    {
        ArgumentNullException.ThrowIfNull(active);
        var (type, payload) = Describe(active);
        return new OutboxMessage(
            EventIdFor(active.VersionId),
            type,
            SchemaVersion,
            KeyOf(active.Kind, active.Key),
            activatedAt,
            CorrelationId: null,
            CausationId: null,
            Topics.Admin,
            payload);
    }

    /// <summary>Cada versão é ativada uma vez só; o id dela basta para o evento não sair duplicado.</summary>
    public static string EventIdFor(Guid versionId) => NameBasedEventId.Create(Namespace, versionId.ToString());

    /// <summary>Perfil de fonte usa o <c>SourceId</c>; política usa o caminho <c>&lt;Kind&gt;/&lt;Key&gt;</c>.</summary>
    public static string KeyOf(RegistryItemKind kind, string key) =>
        kind == RegistryItemKind.SourceProfile ? key : $"{kind}/{key}";

    private static (string Type, JsonElement Payload) Describe(RegistryVersion active)
    {
        var content = ParseContent(active.Content);
        return active.Kind == RegistryItemKind.SourceProfile
            ? (EventTypes.SourceRegistered, JsonSerializer.SerializeToElement(
                new SourceRegistered(active.Key, active.Number, content)))
            : (EventTypes.PolicyChanged, JsonSerializer.SerializeToElement(
                new PolicyChanged(active.Kind.ToString(), active.Key, active.Number, content)));
    }

    private static JsonElement ParseContent(string content)
    {
        using var document = JsonDocument.Parse(content);
        return document.RootElement.Clone();
    }
}
