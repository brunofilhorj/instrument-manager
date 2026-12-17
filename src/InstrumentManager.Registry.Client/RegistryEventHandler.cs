using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Contracts.Avro;
using InstrumentManager.Messaging;

namespace InstrumentManager.Registry.Client;

/// <summary>
/// Consome o <c>im.admin.v1</c> e recarrega o item da versão ativada. O evento traz a configuração completa,
/// então o host não volta à API. A deduplicação é pela versão: reentrega e versão antiga não mudam nada.
/// </summary>
public sealed class RegistryEventHandler(RegistryConfigCatalog catalog) : IEventHandler<object>
{
    private static readonly JsonSerializerOptions EnvelopeJson = new(JsonSerializerDefaults.Web);

    public Task HandleAsync(EventEnvelope<object> envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var (key, published) = Describe(envelope);
        return catalog.ApplyAsync(key, published, cancellationToken);
    }

    private static (RegistryItemKey Key, RegistryActiveVersion Published) Describe(EventEnvelope<object> envelope) =>
        DataOf(envelope) switch
        {
            SourceRegistered registered => (
                RegistryItemKey.ForSourceProfile(registered.SourceId), new RegistryActiveVersion(registered.Version, registered.Profile)),
            PolicyChanged changed => (
                new RegistryItemKey(changed.Kind, changed.Key), new RegistryActiveVersion(changed.Version, changed.Content)),
            _ => throw new InvalidOperationException($"Evento '{envelope.Type}' inesperado no {Topics.Admin}."),
        };

    // Sem o Schema Registry, o envelope vem em JSON e o data chega como JsonElement; o tipo do evento diz o record.
    private static object DataOf(EventEnvelope<object> envelope) =>
        envelope.Data is JsonElement json
            ? json.Deserialize(EventSchemas.ForEventType(envelope.Type).DataType, EnvelopeJson)
              ?? throw new JsonException($"Evento {envelope.EventId} sem dados.")
            : envelope.Data;
}
