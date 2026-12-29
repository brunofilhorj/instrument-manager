using InstrumentManager.Admin.Api;
using InstrumentManager.Hosting;
using InstrumentManager.Master;
using InstrumentManager.Quality;
using InstrumentManager.Query.Api;
using InstrumentManager.Registry.Client;

namespace InstrumentManager.Api;

/// <summary>As APIs num processo só: Admin.Api (Registry), Quality, Query API e a proveniência do Master.</summary>
public static class ApiModules
{
    public static readonly string[] Names = ["Admin", "Quality", "Query", "Master"];

    /// <summary>
    /// A ordem importa: a Admin.Api migra e semeia o Registry na subida, antes de o Quality e a Query API o lerem.
    /// </summary>
    public static IServiceCollection AddApiModules(
        this IServiceCollection services,
        IConfigurationManager configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        // O endereço só liga o Registry nos módulos. A leitura é direta, porque a porta HTTP ainda não abriu na subida.
        configuration[$"{SharedSettings.Section}:Registry:{nameof(RegistryClientOptions.BaseAddress)}"] = "http://in-process/";
        configuration.AddSharedSettings(Names);
        services.AddSingleton<IRegistryReader, InProcessRegistryReader>();
        services.AddAdminApi(configuration, environment);
        services.AddQuality(configuration, environment);
        services.AddQueryApi(configuration, environment);
        services.AddMasterApi(configuration, environment);
        services.AddInstrumentManagerHealth();
        return services;
    }
}
