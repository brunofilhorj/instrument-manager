using InstrumentManager.Domain;

namespace InstrumentManager.Query.Api.Instruments;

/// <summary>
/// Filtro validado da listagem. Sem <paramref name="Status"/>, instrumento Pending fica fora.
/// </summary>
/// <param name="Text">Trecho do nome, do emissor ou de um identificador vigente, ou o <c>instrument_id</c> inteiro.</param>
/// <param name="After">Último <c>instrument_id</c> da página anterior.</param>
public sealed record InstrumentListFilter(
    string? Text,
    InstrumentKind? Kind,
    InstrumentStatus? Status,
    string? IssuerCnpj,
    string? Indexer,
    DateOnly? MaturityFrom,
    DateOnly? MaturityTo,
    Guid? After,
    int Limit)
{
    public const int DefaultLimit = 10;
    public const int MaxLimit = 100;

    private const int CnpjLength = 14;

    /// <summary>
    /// Normaliza e valida os parâmetros. Com algum erro, devolve só os erros, por nome de parâmetro.
    /// </summary>
    public static (InstrumentListFilter? Filter, Dictionary<string, string[]> Errors) Parse(InstrumentListRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = new Dictionary<string, string[]>();
        var kind = EnumNames.Parse<InstrumentKind>(request.Kind);
        if (kind is null && !string.IsNullOrWhiteSpace(request.Kind))
            errors["kind"] = [EnumNames.Hint<InstrumentKind>()];

        var status = EnumNames.Parse<InstrumentStatus>(request.Status);
        if (status is null && !string.IsNullOrWhiteSpace(request.Status))
            errors["status"] = [EnumNames.Hint<InstrumentStatus>()];

        var cnpj = Cnpj(request.IssuerCnpj);
        if (cnpj is not null && cnpj.Length != CnpjLength)
            errors["issuerCnpj"] = [$"Informe os {CnpjLength} caracteres do CNPJ, com ou sem pontuação."];

        if (request.MaturityFrom > request.MaturityTo)
            errors["maturityFrom"] = ["Use uma data até maturityTo."];

        Guid? after = Guid.TryParse(request.Cursor, out var cursor) ? cursor : null;
        if (after is null && !string.IsNullOrWhiteSpace(request.Cursor))
            errors["cursor"] = ["Cursor inválido."];

        if (request.Limit is < 1 or > MaxLimit)
            errors["limit"] = [$"Use de 1 a {MaxLimit}."];

        if (errors.Count > 0)
            return (null, errors);

        var filter = new InstrumentListFilter(
            string.IsNullOrWhiteSpace(request.Q) ? null : request.Q.Trim(),
            kind,
            status,
            cnpj,
            string.IsNullOrWhiteSpace(request.Indexer) ? null : request.Indexer.Trim().ToUpperInvariant(),
            request.MaturityFrom,
            request.MaturityTo,
            after,
            request.Limit ?? DefaultLimit);
        return (filter, errors);
    }

    private static string? Cnpj(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : string.Concat(value.Where(char.IsLetterOrDigit)).ToUpperInvariant();
}
