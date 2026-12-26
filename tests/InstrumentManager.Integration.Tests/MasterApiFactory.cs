using System.Net.Http.Headers;
using InstrumentManager.Auth;
using InstrumentManager.Master.Provenance;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// The HTTP side of the Master over the database of the test, without the workers: <see cref="MasterTestBed"/>
/// creates the schema and applies the candidates. The default client is <c>admin</c>.
/// </summary>
internal sealed class MasterApiFactory(string connectionString) : WebApplicationFactory<ProvenanceStore>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(AuthServiceCollectionExtensions.LocalEnvironment);
        builder.UseSetting("ConnectionStrings:Master", connectionString);
        builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>());
    }

    protected override void ConfigureClient(HttpClient client)
    {
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", ApiAuth.Token(this, LocalUsers.Admin));
    }

    public HttpClient CreateAnonymousClient() => ApiAuth.CreateAnonymousClient(this);

    public HttpClient CreateClientFor(string user) => ApiAuth.CreateAuthenticatedClient(this, user);
}
