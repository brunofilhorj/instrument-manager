using InstrumentManager.Auth;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Query.Api;
using InstrumentManager.Registry.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Sobe a Query API em memória apontando para o banco do teste, no ambiente Local com o emissor de tokens.
/// </summary>
internal sealed class QueryApiFactory(
    string connectionString, IRegistryCollection<EnrichmentType>? enrichmentTypes = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(AuthServiceCollectionExtensions.LocalEnvironment);
        builder.UseSetting($"ConnectionStrings:{QueryServiceCollectionExtensions.ConnectionStringName}", connectionString);
        if (enrichmentTypes is not null)
            builder.ConfigureTestServices(services => services.AddSingleton(enrichmentTypes));
    }

    protected override void ConfigureClient(HttpClient client)
    {
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ApiAuth.Token(this, LocalUsers.Reader));
    }

    public HttpClient CreateAnonymousClient() => ApiAuth.CreateAnonymousClient(this);

    public HttpClient CreateClientFor(string user) => ApiAuth.CreateAuthenticatedClient(this, user);
}
