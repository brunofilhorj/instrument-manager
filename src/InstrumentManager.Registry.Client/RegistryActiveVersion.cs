using System.Text.Json;

namespace InstrumentManager.Registry.Client;

/// <summary>
/// Uma versão Active de um item: o número e o conteúdo no JSON do Registry. É a mesma forma vinda da API,
/// da cópia local e dos eventos do <c>im.admin.v1</c>.
/// </summary>
public sealed record RegistryActiveVersion(int Version, JsonElement Content);
