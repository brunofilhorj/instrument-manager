using InstrumentManager.Auth;
using InstrumentManager.Query.Api.Instruments;
using Npgsql;

namespace InstrumentManager.Query.Api;

public static class QueryServiceCollectionExtensions
{
    public const string ConnectionStringName = "Query";

    public static IServiceCollection AddQueryApi(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddProblemDetails();
        services.AddOpenApi();
        services.AddInstrumentManagerAuth(configuration, environment);
        services.AddSingleton(provider => NpgsqlDataSource.Create(ConnectionString(provider.GetRequiredService<IConfiguration>())));
        services.AddSingleton<InstrumentReadStore>();
        return services;
    }

    private static string ConnectionString(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException($"Connection string '{ConnectionStringName}' ausente.");

        return connectionString;
    }
}
