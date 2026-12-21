using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace InstrumentManager.Registry.Client;

/// <summary>
/// Busca um access token com client credentials e coloca no <c>Authorization</c> de cada chamada ao Admin.Api.
/// O token é reutilizado até perto do vencimento.
/// </summary>
internal sealed class ClientCredentialsHandler : DelegatingHandler
{
    private static readonly TimeSpan RefreshSkew = TimeSpan.FromMinutes(1);

    private readonly RegistryClientOptions _options;
    private readonly HttpClient _tokenClient;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _accessToken;
    private DateTimeOffset _expiresAt;

    public ClientCredentialsHandler(RegistryClientOptions options, HttpMessageHandler inner)
        : base(inner)
    {
        _options = options;
        _tokenClient = new HttpClient { Timeout = options.RequestTimeout };
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(cancellationToken));
        return await base.SendAsync(request, cancellationToken);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tokenClient.Dispose();
            _gate.Dispose();
        }

        base.Dispose(disposing);
    }

    private async Task<string> TokenAsync(CancellationToken cancellationToken)
    {
        if (_accessToken is not null && DateTimeOffset.UtcNow < _expiresAt)
            return _accessToken;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_accessToken is not null && DateTimeOffset.UtcNow < _expiresAt)
                return _accessToken;

            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = _options.ClientId!,
                ["client_secret"] = _options.ClientSecret!,
            });
            using var response = await _tokenClient.PostAsync(_options.TokenEndpoint, content, cancellationToken);
            response.EnsureSuccessStatusCode();
            var token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken)
                ?? throw new InvalidOperationException("Token endpoint returned an empty body.");
            if (string.IsNullOrWhiteSpace(token.AccessToken))
                throw new InvalidOperationException("Token endpoint returned no access_token.");

            _accessToken = token.AccessToken;
            var lifetime = token.ExpiresIn > 0 ? TimeSpan.FromSeconds(token.ExpiresIn) : TimeSpan.FromMinutes(5);
            _expiresAt = DateTimeOffset.UtcNow + lifetime - RefreshSkew;
            return _accessToken;
        }
        finally
        {
            _gate.Release();
        }
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
