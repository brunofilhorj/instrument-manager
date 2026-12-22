namespace InstrumentManager.Messaging;

/// <summary>
/// O registry recusou o schema do tópico por não ler o que já está gravado nele. Antes do congelamento da <c>v1</c>
/// isso acontece quando o contrato mudou no lugar e o ambiente local ainda tem os dados de antes.
/// </summary>
public sealed class IncompatibleTopicSchemaException(string subject, Exception innerException)
    : InvalidOperationException(
        $"O schema do subject '{subject}' é incompatível com o registrado. Em desenvolvimento, zere os volumes: "
        + "docker compose down -v && docker compose up -d --build (apaga banco, tópicos e payloads locais).",
        innerException)
{
    public string Subject { get; } = subject;
}
