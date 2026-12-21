using InstrumentManager.Admin.Api;
using InstrumentManager.Admin.Api.Persistence;
using InstrumentManager.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace InstrumentManager.Integration.Tests.Registry;

/// <summary>
/// Sobe o Admin.Api em memória apontando para o banco do teste, com o Kafka desligado (eventos no log).
/// O <c>Program</c> do Admin.Api é interno; qualquer tipo público do assembly serve de ponto de entrada.
/// O cliente padrão autentica como <c>admin</c> (propor e ler). Aprovar usa <see cref="CreateApproverClient"/>.
/// </summary>
internal sealed class AdminApiFactory(string connectionString) : WebApplicationFactory<RegistryStore>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(AuthServiceCollectionExtensions.LocalEnvironment);
        builder.UseSetting($"ConnectionStrings:{AdminServiceCollectionExtensions.ConnectionStringName}", connectionString);
    }

    protected override void ConfigureClient(HttpClient client)
    {
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ApiAuth.Token(this, LocalUsers.Admin));
    }

    public HttpClient CreateAnonymousClient() => ApiAuth.CreateAnonymousClient(this);

    public HttpClient CreateApproverClient() => ApiAuth.CreateAuthenticatedClient(this, LocalUsers.Approver);

    public HttpClient CreateClientFor(string user) => ApiAuth.CreateAuthenticatedClient(this, user);
}
