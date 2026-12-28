using InstrumentManager.ApiDocs;
using InstrumentManager.Auth;
using InstrumentManager.Messaging;
using InstrumentManager.Query.Api.Instruments;
using InstrumentManager.Registry.Client;
using Npgsql;

namespace InstrumentManager.Query.Api;

public static class QueryServiceCollectionExtensions
{
    public const string ConnectionStringName = "Query";

    public const string RegistrySection = "Query:Registry";

    public const string KafkaSection = "Query:Kafka";

    public static IServiceCollection AddQueryApi(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddProblemDetails();
        services.AddInstrumentManagerApiDocs();
        services.AddInstrumentManagerAuth(configuration, environment);
        services.AddSingleton(provider => NpgsqlDataSource.Create(ConnectionString(provider.GetRequiredService<IConfiguration>())));
        services.AddSingleton<InstrumentReadStore>();
        services.AddSingleton<InstrumentSummaryStore>();
        services.AddSingleton<EnrichmentReadStore>();
        AddEnrichmentTypes(services, configuration);
        return services;
    }

    /// <summary>
    /// Os tipos de enriquecimento dizem o que <c>include=</c> aceita e quem pode ler. Sem <c>Query:Registry</c>, valem
    /// os do código. Com <c>Query:Kafka:Enabled</c>, tipo novo ou alterado vale sem reiniciar.
    /// </summary>
    private static void AddEnrichmentTypes(IServiceCollection services, IConfiguration configuration)
    {
        var options = RegistryClientOptions.From(configuration.GetSection(RegistrySection));
        if (options is null)
        {
            services.AddRegistryCollectionCodeDefault(RegistryItems.EnrichmentTypes);
            return;
        }

        var kafka = configuration.GetValue<bool>($"{KafkaSection}:Enabled")
            ? KafkaOptions.From(configuration.GetSection(KafkaSection))
            : null;
        services
            .AddRegistryClient(options, kafka)
            .AddRegistryCollection(RegistryItems.EnrichmentTypes);
    }

    private static string ConnectionString(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException($"Connection string '{ConnectionStringName}' ausente.");

        return connectionString;
    }
}
