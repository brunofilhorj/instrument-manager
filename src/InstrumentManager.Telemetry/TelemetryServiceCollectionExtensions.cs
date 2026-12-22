using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace InstrumentManager.Telemetry;

/// <summary>
/// OpenTelemetry (traces e métricas) de um host: todas as fontes e medidores <c>InstrumentManager.*</c>, mais as
/// atividades e métricas que o próprio .NET emite para ASP.NET Core e HttpClient (sem pacote de instrumentação, que
/// levaria o framework web aos workers). A exportação OTLP só liga quando <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> está
/// configurado (no compose, o coletor); sem ele, os provedores sobem sem exportador.
/// </summary>
public static class TelemetryServiceCollectionExtensions
{
    public const string ServiceNamespace = "instrument-manager";

    /// <summary>Curinga das <c>ActivitySource</c> e dos <c>Meter</c> do projeto.</summary>
    public const string InstrumentManagerSources = "InstrumentManager.*";

    public const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    private static readonly string[] PlatformSources = ["Microsoft.AspNetCore", "System.Net.Http"];

    private static readonly string[] PlatformMeters = ["Microsoft.AspNetCore.Hosting", "System.Net.Http"];

    public static IServiceCollection AddInstrumentManagerTelemetry(
        this IServiceCollection services,
        IConfiguration configuration,
        string serviceName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        var telemetry = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName, ServiceNamespace))
            .WithTracing(tracing => tracing
                .AddSource(InstrumentManagerSources)
                .AddSource(PlatformSources))
            .WithMetrics(metrics => metrics
                .AddMeter(InstrumentManagerSources)
                .AddMeter(PlatformMeters));

        if (!string.IsNullOrWhiteSpace(configuration[OtlpEndpointKey]))
            telemetry.UseOtlpExporter();

        return services;
    }
}
