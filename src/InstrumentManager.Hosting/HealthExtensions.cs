using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace InstrumentManager.Hosting;

/// <summary>
/// Saúde para o orquestrador, sem credencial. <see cref="ReadyPath"/> consulta o banco; <see cref="LivePath"/> só diz
/// que o processo responde, para uma queda do banco não reiniciar os pods.
/// </summary>
public static class HealthExtensions
{
    public const string ReadyPath = "/health";

    public const string LivePath = "/health/live";

    public static IServiceCollection AddInstrumentManagerHealth(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");
        return services;
    }

    public static IEndpointRouteBuilder MapInstrumentManagerHealth(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapHealthChecks(ReadyPath).AllowAnonymous();
        endpoints.MapHealthChecks(LivePath, new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
        return endpoints;
    }
}
