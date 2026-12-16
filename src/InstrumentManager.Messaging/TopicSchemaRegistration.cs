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

    public static async Task<int> RegisterAsync(ISchemaRegistryClient registry, string topic)
    {
        var subject = SubjectFor(topic);
        await registry.UpdateCompatibilityAsync(Compatibility.Backward, subject);
        return await registry.RegisterSchemaAsync(subject, new Schema(EventSchemas.ForTopic(topic).ToString(), SchemaType.Avro));
    }
}
