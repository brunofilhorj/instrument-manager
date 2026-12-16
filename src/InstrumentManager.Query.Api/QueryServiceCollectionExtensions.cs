using InstrumentManager.Query.Api.Instruments;
using Npgsql;

namespace InstrumentManager.Query.Api;

public static class QueryServiceCollectionExtensions
{
    public const string ConnectionStringName = "Query";

    public static IServiceCollection AddQueryApi(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddProblemDetails();
        services.AddOpenApi();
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
