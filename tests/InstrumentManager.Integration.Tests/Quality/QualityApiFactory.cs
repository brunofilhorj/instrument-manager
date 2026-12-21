using InstrumentManager.Quality;
using InstrumentManager.Quality.Issues;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace InstrumentManager.Integration.Tests.Quality;

/// <summary>
/// Sobe o Quality em memória apontando para o banco do teste, com o Kafka desligado (eventos no log).
/// O <c>Program</c> do Quality é interno; qualquer tipo público do assembly serve de ponto de entrada.
/// </summary>
internal sealed class QualityApiFactory(string connectionString) : WebApplicationFactory<IssueStore>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting($"ConnectionStrings:{QualityServiceCollectionExtensions.ConnectionStringName}", connectionString);
}
