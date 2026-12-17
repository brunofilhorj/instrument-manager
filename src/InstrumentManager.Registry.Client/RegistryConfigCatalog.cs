using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;

namespace InstrumentManager.Registry.Client;

/// <summary>
/// Todos os itens do Registry que o host lê. Carrega na subida, tenta de novo o Registry para quem ficou no
/// fallback e entrega a cada item as versões publicadas. Publica a métrica <c>im.registry.config_origin</c>
/// (valor 1, com o item e a origem em uso como atributos), base do alerta de padrão do código em uso (decisão 23).
/// </summary>
public sealed class RegistryConfigCatalog : IDisposable
{
    public const string MeterName = "InstrumentManager.Registry.Client";

    private readonly IReadOnlyList<IRegistryConfigEntry> _entries;
    private readonly ILogger<RegistryConfigCatalog> _logger;
    private readonly Meter _meter = new(MeterName);

    public RegistryConfigCatalog(IEnumerable<IRegistryConfigEntry> entries, ILogger<RegistryConfigCatalog> logger)
    {
        _entries = entries.ToArray();
        _logger = logger;
        _meter.CreateObservableGauge("im.registry.config_origin", ObserveOrigins, description: "Origem da configuração em uso por item do Registry.");
    }

    public IReadOnlyList<IRegistryConfigEntry> Entries => _entries;

    /// <summary>Há item fora do Registry (na cópia local ou no padrão do código).</summary>
    public bool HasFallbacks => _entries.Any(IsOnFallback);

    public Task LoadAllAsync(CancellationToken cancellationToken) =>
        Task.WhenAll(_entries.Select(entry => entry.LoadAsync(cancellationToken)));

    public Task RetryFallbacksAsync(CancellationToken cancellationToken) =>
        Task.WhenAll(_entries.Where(IsOnFallback).Select(entry => entry.RetryRegistryAsync(cancellationToken)));

    /// <summary>Item que o host não lê é ignorado: o tópico traz a configuração de todos os hosts.</summary>
    public async Task ApplyAsync(RegistryItemKey key, RegistryActiveVersion published, CancellationToken cancellationToken)
    {
        var matching = _entries.Where(entry => entry.Key == key).ToArray();
        if (matching.Length == 0)
        {
            _logger.LogDebug("Registry item {Item} is not used by this host.", key);
            return;
        }

        foreach (var entry in matching)
            await entry.ApplyAsync(published, cancellationToken);
    }

    public void Dispose() => _meter.Dispose();

    private static bool IsOnFallback(IRegistryConfigEntry entry) => entry.Origin != RegistryConfigOrigin.Registry;

    private IEnumerable<Measurement<int>> ObserveOrigins() =>
        _entries.Select(entry => new Measurement<int>(
            1,
            new KeyValuePair<string, object?>("kind", entry.Key.Kind),
            new KeyValuePair<string, object?>("key", entry.Key.Key),
            new KeyValuePair<string, object?>("origin", entry.Origin.ToString())));
}
