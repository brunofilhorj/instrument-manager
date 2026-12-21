using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using InstrumentManager.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace InstrumentManager.Integration.Tests;

/// <summary>Tokens do emissor local para os testes das APIs.</summary>
internal static class ApiAuth
{
    public static HttpClient CreateAnonymousClient<TEntry>(WebApplicationFactory<TEntry> factory)
        where TEntry : class =>
        factory.Server.CreateClient();

    public static HttpClient CreateAuthenticatedClient<TEntry>(WebApplicationFactory<TEntry> factory, string user)
        where TEntry : class
    {
        var client = factory.Server.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(factory, user));
        return client;
    }

    public static string Token<TEntry>(WebApplicationFactory<TEntry> factory, string user)
        where TEntry : class
    {
        if (!LocalUsers.TryGet(user, out var identity))
            throw new InvalidOperationException($"Unknown local user '{user}'.");

        return factory.Services.GetRequiredService<LocalTokenIssuer>().Issue(identity).AccessToken;
    }

    public static async Task<string> RequestTokenAsync(HttpClient client, string user)
    {
        using var response = await client.PostAsJsonAsync("/local/token", new { user });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<TokenBody>();
        return body?.AccessToken ?? throw new InvalidOperationException("Local token endpoint returned no access_token.");
    }

    private sealed record TokenBody([property: JsonPropertyName("access_token")] string? AccessToken);
}
