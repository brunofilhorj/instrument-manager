using InstrumentManager.Query.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Sobe a Query API em memória apontando para o banco do teste.
/// </summary>
internal sealed class QueryApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting($"ConnectionStrings:{QueryServiceCollectionExtensions.ConnectionStringName}", connectionString);
}
