using InstrumentManager.Contracts;
using InstrumentManager.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace InstrumentManager.Registry.Client;

/// <summary>
/// Registro do Registry.Client num host: a carga na subida, as retentativas e, com o Kafka, o reload por evento.
/// Cada item lido é registrado com <see cref="AddRegistryConfig{T}"/> e injetado como <see cref="IRegistryConfig{T}"/>.
/// </summary>
public static class RegistryClientServiceCollectionExtensions
{
    /// <summary>
    /// Sem <paramref name="kafka"/>, não há reload por evento: o host fica com o que carregou na subida
    /// (ou com o que a retentativa trouxer). Um <see cref="IRegistryReader"/> ou <see cref="RegistryApiClient"/>
    /// já registrado prevalece. Vários módulos no mesmo processo podem chamar: o cliente, o reload e cada item são um só.
    /// </summary>
    public static IServiceCollection AddRegistryClient(
        this IServiceCollection services,
        RegistryClientOptions options,
        KafkaOptions? kafka = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        services.TryAddSingleton(options);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(_ => RegistryApiClient.For(options));
        services.TryAddSingleton<IRegistryReader>(provider => provider.GetRequiredService<RegistryApiClient>());
        services.TryAddSingleton(provider => new RegistryLocalCopy(
            options.LocalCopyDirectory, provider.GetRequiredService<ILogger<RegistryLocalCopy>>()));
        services.TryAddSingleton<RegistryConfigCatalog>();
        // Antes do consumidor: a carga por HTTP termina antes de o primeiro evento chegar.
        services.AddHostedService<RegistryClientWorker>();
        if (kafka is not null && !services.Any(service => service.ServiceType == typeof(RegistryEventHandler)))
            AddReloadOnEvents(services, options, kafka);
        return services;
    }

    /// <summary>
    /// Lê o item no host. O valor fica disponível como <see cref="IRegistryConfig{T}"/> (o primeiro item de cada tipo)
    /// e com a chave do item (<c>[FromKeyedServices]</c>). Para ler todos os itens de um tipo, use <see cref="AddRegistryCollection{T}"/>.
    /// Os <see cref="IRegistryConfigObserver{T}"/> registrados no host são avisados a cada versão nova do item.
    /// </summary>
    public static IServiceCollection AddRegistryConfig<T>(this IServiceCollection services, RegistryItem<T> item)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(item);
        var serviceKey = item.Key.Key;
        if (services.Any(service => service.ServiceType == typeof(RegistryConfig<T>) && Equals(service.ServiceKey, serviceKey)))
            return services;

        services.AddKeyedSingleton(serviceKey, (provider, _) => new RegistryConfig<T>(
            item,
            provider.GetRequiredService<IRegistryReader>(),
            provider.GetRequiredService<RegistryLocalCopy>(),
            provider.GetRequiredService<ILogger<RegistryConfig<T>>>(),
            provider.GetServices<IRegistryConfigObserver<T>>()));
        services.AddKeyedSingleton<IRegistryConfig<T>>(
            serviceKey, (provider, key) => provider.GetRequiredKeyedService<RegistryConfig<T>>(key));
        services.TryAddSingleton<IRegistryConfig<T>>(provider => provider.GetRequiredKeyedService<RegistryConfig<T>>(serviceKey));
        services.AddSingleton<IRegistryConfigEntry>(provider => provider.GetRequiredKeyedService<RegistryConfig<T>>(serviceKey));
        return services;
    }

    /// <summary>
    /// Para host com o Registry desligado: o item fica no padrão do código, sem carga, retentativa nem reload.
    /// Injetado do mesmo jeito que <see cref="AddRegistryConfig{T}"/> registra (com e sem a chave do item).
    /// </summary>
    public static IServiceCollection AddRegistryCodeDefault<T>(this IServiceCollection services, RegistryItem<T> item)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(item);
        var config = new CodeDefaultRegistryConfig<T>(item);
        services.AddKeyedSingleton<IRegistryConfig<T>>(item.Key.Key, config);
        services.TryAddSingleton<IRegistryConfig<T>>(config);
        return services;
    }

    /// <summary>
    /// Lê todos os itens de um tipo, inclusive os criados com o host no ar, e os expõe como
    /// <see cref="IRegistryCollection{T}"/>.
    /// </summary>
    public static IServiceCollection AddRegistryCollection<T>(this IServiceCollection services, RegistryItemSet<T> set)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(set);
        if (services.Any(service => service.ServiceType == typeof(RegistryCollection<T>)))
            return services;

        services.AddSingleton(provider => new RegistryCollection<T>(
            set,
            provider.GetRequiredService<IRegistryReader>(),
            provider.GetRequiredService<RegistryLocalCopy>(),
            provider.GetRequiredService<ILoggerFactory>(),
            provider.GetServices<IRegistryConfigObserver<T>>()));
        services.AddSingleton<IRegistryCollection<T>>(provider => provider.GetRequiredService<RegistryCollection<T>>());
        services.AddSingleton<IRegistryCollectionEntry>(provider => provider.GetRequiredService<RegistryCollection<T>>());
        return services;
    }

    /// <summary>Para host com o Registry desligado: a coleção fica nos padrões do código.</summary>
    public static IServiceCollection AddRegistryCollectionCodeDefault<T>(this IServiceCollection services, RegistryItemSet<T> set)
        where T : class =>
        services.AddSingleton<IRegistryCollection<T>>(new CodeDefaultRegistryCollection<T>(set));

    // Grupo novo a cada subida: lê o tópico compactado desde o início, e a versão descarta o que já está em uso.
    private static void AddReloadOnEvents(IServiceCollection services, RegistryClientOptions options, KafkaOptions kafka) =>
        services
            .AddKafkaMessaging(kafka)
            .AddKafkaConsumer<object, RegistryEventHandler>(new KafkaConsumerOptions
            {
                Topic = Topics.Admin,
                GroupId = $"{options.ConsumerGroupPrefix}.{Guid.CreateVersion7():n}",
            });
}
