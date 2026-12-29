using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace InstrumentManager.Registry.Client;

/// <summary>
/// Lê do Admin.Api a versão Active de um item (<c>GET /registry/items/{kind}/{key}/active</c>) e a lista de itens.
/// Assume o <see cref="HttpClient"/> recebido, com o endereço base e o timeout já configurados.
/// Falha de rede, timeout e erro do servidor sobem como exceção; quem chama decide o fallback.
/// </summary>
public sealed class RegistryApiClient(HttpClient http) : IRegistryReader, IDisposable
{
    /// <summary>Cliente com o endereço e o timeout das opções.</summary>
    public static RegistryApiClient For(RegistryClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        HttpMessageHandler handler = new HttpClientHandler();
        if (options.HasClientCredentials)
            handler = new ClientCredentialsHandler(options, handler);

        return new RegistryApiClient(new HttpClient(handler) { BaseAddress = options.BaseAddress, Timeout = options.RequestTimeout });
    }

    /// <summary>A versão Active, ou <c>null</c> se o item não existe no Registry.</summary>
    public async Task<RegistryActiveVersion?> GetActiveAsync(RegistryItemKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        using var response = await http.GetAsync(ActivePath(key), cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RegistryActiveVersion>(RegistryContent.Options, cancellationToken);
    }

    /// <summary>As chaves dos itens do tipo que têm versão Active.</summary>
    public async Task<IReadOnlyList<string>> ListActiveKeysAsync(string kind, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        var items = await http.GetFromJsonAsync<IReadOnlyList<ListedItem>>("registry/items", RegistryContent.Options, cancellationToken)
            ?? throw new JsonException("Registry returned an empty item list.");
        return items
            .Where(item => item.ActiveVersion is not null && string.Equals(item.Kind, kind, StringComparison.Ordinal))
            .Select(item => item.Key)
            .ToArray();
    }

    /// <summary>
    /// Falha de rede, timeout ou resposta ilegível. O timeout do HttpClient chega como TaskCanceledException sem o
    /// token de quem chamou cancelado.
    /// </summary>
    internal static bool IsUnavailable(Exception exception, CancellationToken cancellationToken) =>
        exception is RegistryUnavailableException or HttpRequestException or JsonException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    public void Dispose() => http.Dispose();

    // Caminho relativo: um prefixo no endereço base (com barra no fim) é preservado.
    private static string ActivePath(RegistryItemKey key) =>
        $"registry/items/{Uri.EscapeDataString(key.Kind)}/{Uri.EscapeDataString(key.Key)}/active";

    private sealed record ListedItem(string Kind, string Key, int? ActiveVersion);
}
