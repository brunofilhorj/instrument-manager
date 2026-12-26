using System.Text.Json;

namespace InstrumentManager.Query.Api.Instruments;

/// <summary>
/// Parâmetros de <c>GET /instruments</c> como chegam na URL. <see cref="InstrumentListFilter.Parse"/> os valida.
/// </summary>
public sealed record InstrumentListRequest(
    string? Q,
    string? Kind,
    string? Status,
    string? IssuerCnpj,
    string? Indexer,
    DateOnly? MaturityFrom,
    DateOnly? MaturityTo,
    string? Cursor,
    int? Limit)
{
    private static readonly string[] ParameterNames =
        typeof(InstrumentListRequest).GetProperties()
            .Select(property => JsonNamingPolicy.CamelCase.ConvertName(property.Name))
            .ToArray();

    /// <summary>
    /// Um erro por parâmetro que a listagem não conhece. Ignorá-lo devolveria uma lista sem o filtro ou a primeira
    /// página de novo, sem aviso.
    /// </summary>
    public static Dictionary<string, string[]> UnknownParameterErrors(IEnumerable<string> names) =>
        names
            .Where(name => !ParameterNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(name => name, _ => new[] { $"Parâmetro desconhecido. Use: {string.Join(", ", ParameterNames)}." });
}
