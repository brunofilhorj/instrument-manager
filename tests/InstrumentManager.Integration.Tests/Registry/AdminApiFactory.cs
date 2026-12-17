using InstrumentManager.Admin.Api;
using InstrumentManager.Admin.Api.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace InstrumentManager.Integration.Tests.Registry;

/// <summary>
/// Sobe o Admin.Api em memória apontando para o banco do teste, com o Kafka desligado (eventos no log).
/// O <c>Program</c> do Admin.Api é interno; qualquer tipo público do assembly serve de ponto de entrada.
/// </summary>
internal sealed class AdminApiFactory(string connectionString) : WebApplicationFactory<RegistryStore>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting($"ConnectionStrings:{AdminServiceCollectionExtensions.ConnectionStringName}", connectionString);
}
