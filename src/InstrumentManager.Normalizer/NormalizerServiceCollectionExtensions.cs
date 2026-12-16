using InstrumentManager.Landing.Storage;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Normalizer.Pipeline;
using InstrumentManager.Sources.Inoa;
using Npgsql;

namespace InstrumentManager.Normalizer;

public static class NormalizerServiceCollectionExtensions
{
    public static IServiceCollection AddNormalizer(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString("Normalizer");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'Normalizer' ausente.");

        var storagePath = configuration["Normalizer:StoragePath"];
        if (string.IsNullOrWhiteSpace(storagePath))
            throw new InvalidOperationException("Normalizer:StoragePath ausente.");

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<IRawStorage>(_ => new LocalDiskRawStorage(storagePath));
        services.AddSingleton<IAliasCache, InMemoryAliasCache>();
        services.AddSingleton(provider => new InoaMapper(provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IdentityResolver>();
        services.AddSingleton<CandidateChannel>();
        if (TransportOf(configuration) == CandidateTransport.Memory)
            services.AddSingleton<ICandidatePublisher>(provider => provider.GetRequiredService<CandidateChannel>());
        else
            services.AddSingleton<ICandidatePublisher, CandidateInboxPublisher>();
        services.AddSingleton<NormalizerInbox>();
        services.AddSingleton<CandidateProcessor>();
        services.AddSingleton<NormalizerPump>();
        services.AddHostedService<NormalizerDatabaseInitializer>();
        services.AddHostedService<NormalizerWorker>();
        return services;
    }

    private static CandidateTransport TransportOf(IConfiguration configuration)
    {
        var configured = configuration["Normalizer:CandidateTransport"];
        if (string.IsNullOrWhiteSpace(configured))
            return CandidateTransport.Inbox;

        return Enum.TryParse<CandidateTransport>(configured, ignoreCase: true, out var transport)
               && Enum.IsDefined(transport)
            ? transport
            : throw new InvalidOperationException(
                $"Normalizer:CandidateTransport '{configured}' inválido. Use Inbox ou Memory.");
    }
}
