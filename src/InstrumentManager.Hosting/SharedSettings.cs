using Microsoft.Extensions.Configuration;

namespace InstrumentManager.Hosting;

/// <summary>
/// Configuração comum aos módulos que rodam no mesmo processo. Cada módulo continua lendo a própria seção
/// (<c>Master:Kafka</c>, <c>ConnectionStrings:Master</c>), mas o processo tem um cliente do Kafka, um do Registry e um
/// armazenamento: valores diferentes por módulo seriam ignorados em silêncio. Por isso o comum é informado uma vez.
/// </summary>
public static class SharedSettings
{
    /// <summary>Tudo abaixo desta seção é copiado para a seção de cada módulo e prevalece sobre ela.</summary>
    public const string Section = "Shared";

    /// <summary>A connection string única, copiada para a de cada módulo.</summary>
    public const string ConnectionStringName = "InstrumentManager";

    public static IConfigurationManager AddSharedSettings(this IConfigurationManager configuration, params string[] modules)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(modules);

        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException($"Connection string '{ConnectionStringName}' ausente.");

        var shared = configuration.GetSection(Section).AsEnumerable(makePathsRelative: true)
            .Where(setting => !string.IsNullOrWhiteSpace(setting.Value))
            .ToArray();
        var settings = new Dictionary<string, string?>();
        foreach (var module in modules)
        {
            settings[$"ConnectionStrings:{module}"] = connectionString;
            foreach (var (key, value) in shared)
                settings[$"{module}:{key}"] = value;
        }

        configuration.AddInMemoryCollection(settings);
        return configuration;
    }
}
