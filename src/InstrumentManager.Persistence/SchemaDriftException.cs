namespace InstrumentManager.Persistence;

/// <summary>
/// O banco foi criado por uma migração diferente da que está no código. Nada é alterado: apagar dado é decisão
/// de quem opera o ambiente.
/// </summary>
public sealed class SchemaDriftException(string journal, string reason)
    : InvalidOperationException(
        $"O banco não corresponde ao schema do código (diário '{journal}': {reason}). Em desenvolvimento, zere os volumes: "
        + "docker compose down -v && docker compose up -d --build (apaga banco, tópicos e payloads locais).")
{
    public string Journal { get; } = journal;
}
