namespace InstrumentManager.Query.Api.Instruments;

/// <summary>
/// Item da listagem: o bastante para reconhecer o instrumento. O registro completo está em <paramref name="Href"/>.
/// </summary>
/// <param name="InstrumentId">UUID v7 do instrumento.</param>
/// <param name="Name">Nome vigente. Nulo em instrumento Pending sem nome resolvido.</param>
/// <param name="Kind">Classe canônica.</param>
/// <param name="Status">Status atual no modelo de leitura.</param>
/// <param name="Version">Versões publicadas. Não muda quando só <c>heldFields</c> muda.</param>
/// <param name="Aliases">Identificadores externos vigentes.</param>
/// <param name="IssuerCnpj">CNPJ do emissor; em fundo listado, o do próprio fundo.</param>
/// <param name="IssuerName">Nome do emissor; em fundo listado, o do próprio fundo.</param>
/// <param name="Indexer">Indexador, só em renda fixa.</param>
/// <param name="MaturityDate">Vencimento, só em renda fixa.</param>
/// <param name="Href">Caminho do registro completo.</param>
public sealed record InstrumentSummaryView(
    Guid InstrumentId,
    string? Name,
    string Kind,
    string Status,
    long Version,
    IReadOnlyList<AliasView> Aliases,
    string? IssuerCnpj,
    string? IssuerName,
    string? Indexer,
    DateOnly? MaturityDate,
    string? Href = null);
