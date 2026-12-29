using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace InstrumentManager.Registry.Client;

/// <summary>
/// Coleção de um tipo do Registry. Na subida lista os itens pela API; sem ela, usa as cópias locais e os padrões do
/// código. Cada item é um <see cref="RegistryConfig{T}"/>, com o mesmo fallback e a mesma regra de versão. Um evento
/// com chave desconhecida cria o item. As atualizações são serializadas; a leitura não trava.
/// </summary>
public sealed class RegistryCollection<T> : IRegistryCollection<T>, IRegistryCollectionEntry, IDisposable
    where T : class
{
    private readonly ConcurrentDictionary<string, RegistryConfig<T>> _items = new(StringComparer.OrdinalIgnoreCase);
    private readonly IRegistryReader _registry;
    private readonly RegistryLocalCopy _localCopy;
    private readonly ILoggerFactory _loggers;
    private readonly ILogger<RegistryCollection<T>> _logger;
    private readonly IReadOnlyList<IRegistryConfigObserver<T>> _observers;
    private readonly SemaphoreSlim _updates = new(1, 1);
    private volatile bool _isComplete;

    public RegistryCollection(
        RegistryItemSet<T> set,
        IRegistryReader registry,
        RegistryLocalCopy localCopy,
        ILoggerFactory loggers,
        IEnumerable<IRegistryConfigObserver<T>>? observers = null)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(loggers);
        Kind = set.Kind;
        _registry = registry;
        _localCopy = localCopy;
        _loggers = loggers;
        _logger = loggers.CreateLogger<RegistryCollection<T>>();
        _observers = observers?.ToArray() ?? [];
        foreach (var item in set.CodeDefaults)
            _items[item.Key.Key] = Create(item);
    }

    public string Kind { get; }

    public bool IsComplete => _isComplete;

    public IReadOnlyList<IRegistryConfig<T>> All => Ordered();

    public IReadOnlyList<IRegistryConfigEntry> Entries => Ordered();

    public IRegistryConfig<T>? Find(string key) => _items.GetValueOrDefault(key);

    public Task LoadAsync(CancellationToken cancellationToken) =>
        UnderUpdateLockAsync(
            async () =>
            {
                // Em paralelo: com o Admin.Api fora do ar, a subida espera um timeout só.
                var known = Task.WhenAll(Ordered().Select(item => item.LoadAsync(cancellationToken)));
                await DiscoverAsync(cancellationToken);
                await known;
            },
            cancellationToken);

    public Task RetryRegistryAsync(CancellationToken cancellationToken) =>
        UnderUpdateLockAsync(
            async () =>
            {
                if (!_isComplete)
                    await DiscoverAsync(cancellationToken);

                // Cada item já no Registry ignora a chamada.
                await Task.WhenAll(Ordered().Select(item => item.RetryRegistryAsync(cancellationToken)));
            },
            cancellationToken);

    public Task ApplyAsync(RegistryItemKey key, RegistryActiveVersion published, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        return UnderUpdateLockAsync(
            async () =>
            {
                if (_items.TryGetValue(key.Key, out var known))
                {
                    await known.ApplyAsync(published, cancellationToken);
                    return;
                }

                // Só entra na coleção depois de aceito: conteúdo inválido sobe como exceção e não deixa item sem valor.
                var created = Create(new RegistryItem<T>(key));
                await created.ApplyAsync(published, cancellationToken);
                Add(created);
            },
            cancellationToken);
    }

    public void Dispose()
    {
        foreach (var item in _items.Values)
            item.Dispose();
        _updates.Dispose();
    }

    /// <summary>Acrescenta os itens que o host ainda não conhece, pela lista do Registry ou, sem ela, pelas cópias locais.</summary>
    private async Task DiscoverAsync(CancellationToken cancellationToken)
    {
        var listed = await TryListAsync(cancellationToken);
        var missing = (listed ?? _localCopy.KeysOf(Kind))
            .Where(key => !_items.ContainsKey(key))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(key => Create(new RegistryItem<T>(new RegistryItemKey(Kind, key))))
            .ToArray();
        await Task.WhenAll(missing.Select(item => item.LoadAsync(cancellationToken)));
        foreach (var item in missing.Where(item => item.HasValue))
            Add(item);

        _isComplete = listed is not null && missing.All(item => item.HasValue);
    }

    private async Task<IReadOnlyList<string>?> TryListAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _registry.ListActiveKeysAsync(Kind, cancellationToken);
        }
        catch (Exception exception) when (RegistryApiClient.IsUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning("Registry unavailable to list {Kind}: {Reason}", Kind, exception.Message);
            return null;
        }
    }

    private void Add(RegistryConfig<T> item)
    {
        _items[item.Key.Key] = item;
        _logger.LogInformation("Registry item {Item} added to the host.", item.Key);
    }

    private RegistryConfig<T> Create(RegistryItem<T> item) =>
        new(item, _registry, _localCopy, _loggers.CreateLogger<RegistryConfig<T>>(), _observers);

    private RegistryConfig<T>[] Ordered() =>
        _items.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase).Select(entry => entry.Value).ToArray();

    private async Task UnderUpdateLockAsync(Func<Task> update, CancellationToken cancellationToken)
    {
        await _updates.WaitAsync(cancellationToken);
        try
        {
            await update();
        }
        finally
        {
            _updates.Release();
        }
    }
}
