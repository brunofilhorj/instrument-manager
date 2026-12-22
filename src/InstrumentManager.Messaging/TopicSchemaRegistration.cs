using System.Net;
using Confluent.SchemaRegistry;
using InstrumentManager.Contracts.Avro;

namespace InstrumentManager.Messaging;

/// <summary>
/// Registra o schema de um tópico no subject <c>&lt;tópico&gt;-value</c> (TopicNameStrategy), com compatibilidade
/// <c>BACKWARD</c> no subject. Idempotente: o registry devolve o id que já existe para o mesmo schema.
/// </summary>
public static class TopicSchemaRegistration
{
    public static string SubjectFor(string topic) => topic + "-value";

    public static Task<int> RegisterAsync(ISchemaRegistryClient registry, string topic) =>
        RegisterAsync(registry, topic, EventSchemas.ForTopic(topic).ToString());

    /// <exception cref="IncompatibleTopicSchemaException">O schema não lê o que o subject já tem.</exception>
    public static async Task<int> RegisterAsync(ISchemaRegistryClient registry, string topic, string schemaJson)
    {
        var subject = SubjectFor(topic);
        await registry.UpdateCompatibilityAsync(Compatibility.Backward, subject);
        try
        {
            return await registry.RegisterSchemaAsync(subject, new Schema(schemaJson, SchemaType.Avro));
        }
        catch (SchemaRegistryException exception) when (exception.Status == HttpStatusCode.Conflict)
        {
            throw new IncompatibleTopicSchemaException(subject, exception);
        }
    }
}
