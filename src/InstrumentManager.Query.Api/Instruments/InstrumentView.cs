using System.Text.Json;

namespace InstrumentManager.Query.Api.Instruments;

/// <summary>
/// Instrumento consolidado como a Query API devolve.
/// </summary>
/// <param name="InstrumentId">UUID v7 do instrumento.</param>
/// <param name="Kind">Classe canônica.</param>
/// <param name="Status">Status atual no modelo de leitura.</param>
/// <param name="Version">Versões publicadas (created + updated). Zero enquanto o instrumento não foi publicado.</param>
/// <param name="AsOf">Data de mercado da visão. Nula na visão vigente.</param>
/// <param name="IsPending">Instrumento novo com conflito crítico, ainda não publicado.</param>
/// <param name="HeldFields">Caminhos com valor segurado por divergência ou falha de validação.</param>
/// <param name="Fields">Campos consolidados por caminho, válidos na data pedida.</param>
/// <param name="Aliases">Identificadores externos válidos na data pedida.</param>
public sealed record InstrumentView(
    Guid InstrumentId,
    string Kind,
    string Status,
    long Version,
    DateOnly? AsOf,
    bool IsPending,
    IReadOnlyList<string> HeldFields,
    IReadOnlyDictionary<string, JsonElement> Fields,
    IReadOnlyList<AliasView> Aliases);
