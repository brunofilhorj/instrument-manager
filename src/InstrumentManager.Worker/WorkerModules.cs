using InstrumentManager.Enrichment;
using InstrumentManager.Hosting;
using InstrumentManager.Landing;
using InstrumentManager.Master;
using InstrumentManager.Normalizer;

namespace InstrumentManager.Worker;

/// <summary>O processamento num processo só: Landing, Normalizer, Master e Enrichment.</summary>
public static class WorkerModules
{
    public static readonly string[] Names = ["Landing", "Normalizer", "Master", "Enrichment"];

    /// <summary>
    /// A ordem importa: os serviços de fundo sobem na ordem de registro, e o Master espera as migrações do Landing e
    /// do Normalizer. Registrado antes deles, esperaria para sempre.
    /// </summary>
    public static IServiceCollection AddWorkerModules(
        this IServiceCollection services,
        IConfigurationManager configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        configuration.AddSharedSettings(Names);
        services.AddLanding(configuration);
        services.AddNormalizer(configuration, environment.EnvironmentName);
        services.AddMaster(configuration);
        services.AddEnrichment(configuration, environment.EnvironmentName);
        return services;
    }
}
