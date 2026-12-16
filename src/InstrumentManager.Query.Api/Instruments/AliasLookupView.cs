namespace InstrumentManager.Query.Api.Instruments;

/// <summary>
/// Resultado da busca por alias. O ISIN identifica o papel e pode apontar para mais de uma linha
/// (ENBR3 e ENBR3F). Nesse caso a resposta traz todas e marca a ambiguidade.
/// </summary>
public sealed record AliasLookupView(
    string IdType,
    string IdValue,
    DateOnly? AsOf,
    IReadOnlyList<InstrumentView> Instruments)
{
    public bool IsAmbiguous => Instruments.Count > 1;
}
