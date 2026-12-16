using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace InstrumentManager.Query.Api.Instruments;

/// <summary>
/// Formato de <c>fields</c> na resposta da Query API.
/// </summary>
public enum FieldLayout
{
    /// <summary>JSON aninhado por segmento do caminho: <c>{"fixedIncome": {"indexer": "CDI"}}</c>. É o padrão.</summary>
    Nested,

    /// <summary>Uma chave por caminho canônico: <c>{"fixedIncome.indexer": "CDI"}</c>.</summary>
    Flat,
}

/// <summary>
/// Escolhe o formato de <c>fields</c> pelo header <c>Accept</c> e monta o JSON aninhado a partir dos caminhos.
/// Funções puras, sem I/O.
/// </summary>
public static class FieldLayouts
{
    public const string NestedMediaType = "application/json";
    public const string FlatMediaType = "application/vnd.instrument-manager.flat+json";

    /// <summary>
    /// Devolve o formato pedido ou <c>null</c> quando nenhum tipo aceito é servido (406).
    /// Sem <c>Accept</c>, ou com <c>*/*</c> ou <c>application/*</c>, vale o JSON aninhado.
    /// Entre tipos aceitos vence o de maior <c>q</c>; no empate, o primeiro da lista.
    /// </summary>
    public static FieldLayout? Negotiate(IList<MediaTypeHeaderValue> accept)
    {
        ArgumentNullException.ThrowIfNull(accept);
        if (accept.Count == 0)
            return FieldLayout.Nested;

        foreach (var range in accept.OrderByDescending(range => range.Quality ?? 1.0))
        {
            if (range.Quality is 0)
                continue;

            if (Is(range.MediaType, FlatMediaType))
                return FieldLayout.Flat;

            if (Is(range.MediaType, NestedMediaType) || Is(range.MediaType, "application/*") || Is(range.MediaType, "*/*"))
                return FieldLayout.Nested;
        }

        return null;
    }

    public static string MediaType(FieldLayout layout) =>
        layout == FieldLayout.Flat ? FlatMediaType : NestedMediaType;

    /// <summary>
    /// Monta o JSON aninhado a partir dos campos por caminho (<c>fixedIncome.indexer</c>).
    /// Valor objeto é folha: não se mistura com caminhos mais longos.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Um caminho é folha e prefixo de outro (<c>a</c> e <c>a.b</c>), ou tem segmento vazio.
    /// O modelo canônico não permite isso; se acontecer é defeito de mapeamento, não dado a contornar.
    /// </exception>
    public static IReadOnlyDictionary<string, JsonElement> Nest(IReadOnlyDictionary<string, JsonElement> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);

        var root = new JsonObject();
        var branches = new HashSet<JsonObject>(ReferenceEqualityComparer.Instance) { root };
        foreach (var (path, value) in fields.OrderBy(field => field.Key, StringComparer.Ordinal))
        {
            var segments = path.Split('.');
            if (segments.Any(string.IsNullOrEmpty))
                throw new InvalidOperationException($"O caminho '{path}' tem segmento vazio.");

            var node = root;
            foreach (var segment in segments[..^1])
            {
                if (!node.TryGetPropertyValue(segment, out var child))
                {
                    var branch = new JsonObject();
                    branches.Add(branch);
                    node[segment] = branch;
                    node = branch;
                }
                else if (child is JsonObject branch && branches.Contains(branch))
                {
                    node = branch;
                }
                else
                {
                    throw Collision(path);
                }
            }

            if (node.ContainsKey(segments[^1]))
                throw Collision(path);

            node[segments[^1]] = JsonNode.Parse(value.GetRawText());
        }

        var nested = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (key, node) in root)
            nested[key] = JsonSerializer.SerializeToElement(node);

        return nested;
    }

    private static bool Is(StringSegment mediaType, string expected) =>
        StringSegment.Equals(mediaType, expected, StringComparison.OrdinalIgnoreCase);

    private static InvalidOperationException Collision(string path) =>
        new($"O caminho '{path}' é valor e prefixo de outro caminho ao mesmo tempo.");
}
