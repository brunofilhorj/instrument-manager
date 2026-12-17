using System.Text.Json;

namespace InstrumentManager.Contracts;

/// <summary>
/// Registro consolidado completo de um instrumento, na mesma forma do modelo de leitura.
/// Sai no tópico compactado <c>im.instrument.state.v1</c> para quem entra depois reconstruir o estado sem ler o histórico.
/// </summary>
/// <param name="InstrumentId">UUID v7 do instrumento. É também a chave da mensagem.</param>
/// <param name="Kind">Classe canônica.</param>
/// <param name="Status">Status atual.</param>
/// <param name="Version">Versões publicadas (created + updated).</param>
/// <param name="IsPending">Instrumento novo com conflito crítico. O Master não emite state de Pending.</param>
/// <param name="HeldFields">Caminhos com valor segurado.</param>
/// <param name="Fields">Campos vigentes, um por caminho canônico, em ordem de caminho.</param>
/// <param name="Aliases">Identificadores externos vigentes.</param>
public sealed record InstrumentState(
    string InstrumentId,
    string Kind,
    string Status,
    long Version,
    bool IsPending,
    IReadOnlyList<string> HeldFields,
    IReadOnlyList<InstrumentStateField> Fields,
    IReadOnlyList<InstrumentStateAlias> Aliases);

public sealed record InstrumentStateField(
    string Path,
    JsonElement Value);

public sealed record InstrumentStateAlias(
    string IdType,
    string IdValue,
    string SourceSystem);
