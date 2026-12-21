using InstrumentManager.Auth;
using InstrumentManager.Quality;
using InstrumentManager.Quality.Issues;
using InstrumentManager.Quality.Outbox;
using InstrumentManager.Quality.Sla;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace InstrumentManager.Integration.Tests.Quality;

/// <summary>
/// Sobe o Quality em memória apontando para o banco do teste, com o Kafka desligado (eventos no log).
/// O <c>Program</c> do Quality é interno; qualquer tipo público do assembly serve de ponto de entrada.
/// O worker de SLA fica parado: o teste chama <see cref="SlaJob"/> com o relógio que ele controla.
/// O cliente padrão autentica como <c>curator</c>.
/// </summary>
internal sealed class QualityApiFactory(string connectionString, TimeProvider? clock = null) : WebApplicationFactory<IssueStore>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(AuthServiceCollectionExtensions.LocalEnvironment);
        builder.UseSetting($"ConnectionStrings:{QualityServiceCollectionExtensions.ConnectionStringName}", connectionString);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.AddHostedService<QualityDatabaseInitializer>();
            services.AddHostedService<OutboxWorker>();
            if (clock is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(clock);
            }
        });
    }

    protected override void ConfigureClient(HttpClient client)
    {
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ApiAuth.Token(this, LocalUsers.Curator));
    }

    public HttpClient CreateAnonymousClient() => ApiAuth.CreateAnonymousClient(this);

    public HttpClient CreateClientFor(string user) => ApiAuth.CreateAuthenticatedClient(this, user);
}
