namespace InstrumentManager.Domain;

/// <summary>
/// Escopo de unicidade de um <see cref="IdentifierType"/>.
/// <see cref="Paper"/> é o ISIN: identifica o Security e pode repetir entre linhas negociáveis.
/// </summary>
public enum IdentifierScope
{
    Global,
    Source,
    Paper,
}
