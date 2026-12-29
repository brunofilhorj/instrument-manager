using Microsoft.Extensions.Logging;

namespace InstrumentManager.Registry.Client;

/// <summary>
/// Configuração de um item com fallback em cascata (requisito 3.4): Registry → última carregada → padrão do código.
/// Toda versão vinda do Registry (pela API ou por evento) é gravada na cópia local. As atualizações são serializadas;
/// a leitura de <see cref="Current"/> não trava e sempre vê um valor inteiro. Cada troca de versão avisa os
/// <see cref="IRegistryConfigObserver{T}"/> do host.
/// </summary>
public sealed class RegistryConfig<T> : IRegistryConfig<T>, IRegistryConfigEntry, IDisposable
    where T : class
{
    private readonly RegistryItem<T> _item;
    private readonly IRegistryReader _registry;
    private readonly RegistryLocalCopy _localCopy;
    private readonly ILogger<RegistryConfig<T>> _logger;
    private readonly IReadOnlyList<IRegistryConfigObserver<T>> _observers;
    private readonly SemaphoreSlim _updates = new(1, 1);
    private volatile Snapshot _snapshot;

    public RegistryConfig(
        RegistryItem<T> item,
        IRegistryReader registry,
        RegistryLocalCopy localCopy,
        ILogger<RegistryConfig<T>> logger,
        IEnumerable<IRegistryConfigObserver<T>>? observers = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        _item = item;
        _registry = registry;
        _localCopy = localCopy;
        _logger = logger;
        _observers = observers?.ToArray() ?? [];
        // Até a carga da subida, vale o padrão do código: Current nunca fica sem valor.
        _snapshot = new Snapshot(item.CodeDefault, RegistryConfigOrigin.CodeDefault, Version: null);
    }

    public RegistryItemKey Key => _item.Key;

    /// <summary>Falso só para item sem padrão do código que ainda não carregou nenhuma versão.</summary>
    public bool HasValue => _snapshot.Value is not null;

    public T Current => _snapshot.Value
        ?? throw new InvalidOperationException($"Registry item {Key} has no version loaded.");

    public RegistryConfigOrigin Origin => _snapshot.Origin;

    public int? Version => _snapshot.Version;

    public Task LoadAsync(CancellationToken cancellationToken) =>
        UnderUpdateLockAsync(
            async () =>
            {
                if (await TryAdoptFromRegistryAsync(cancellationToken) || await TryAdoptLocalCopyAsync(cancellationToken))
                    return;

                if (_item.CodeDefault is null)
                {
                    _logger.LogWarning("Registry item {Item} has no version to load and no code default.", Key);
                    return;
                }

                Adopt(new Snapshot(_item.CodeDefault, RegistryConfigOrigin.CodeDefault, Version: null));
            },
            cancellationToken);

    public Task RetryRegistryAsync(CancellationToken cancellationToken) =>
        UnderUpdateLockAsync(
            async () =>
            {
                // Um evento pode ter trazido a versão do Registry enquanto a retentativa esperava a vez.
                if (Origin != RegistryConfigOrigin.Registry)
                    await TryAdoptFromRegistryAsync(cancellationToken);
            },
            cancellationToken);

    /// <summary>
    /// Conteúdo inválido sobe como exceção: o consumidor retenta e desvia o evento para a DLQ, e o valor em uso fica.
    /// </summary>
    public Task ApplyAsync(RegistryActiveVersion published, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(published);
        return UnderUpdateLockAsync(
            async () =>
            {
                if (IsStale(published))
                {
                    _logger.LogDebug("Ignoring version {Version} of registry item {Item}: version {Current} is in use.", published.Version, Key, Version);
                    return;
                }

                var value = RegistryContent.Parse<T>(published.Content);
                // A versão só fica visível depois da cópia local: um Stop no meio não deixa a memória na frente do disco.
                await _localCopy.SaveAsync(Key, published, cancellationToken);
                Adopt(new Snapshot(value, RegistryConfigOrigin.Registry, published.Version));
            },
            cancellationToken);
    }

    public void Dispose() => _updates.Dispose();

    /// <summary>
    /// Um consumidor novo lê o tópico desde o início, com versões antigas antes da vigente: elas não podem
    /// rebaixar o valor em uso. A mesma versão só é reaplicada para trocar a origem (cópia local → Registry).
    /// </summary>
    private bool IsStale(RegistryActiveVersion published) =>
        Version is { } current
        && (published.Version < current || (published.Version == current && Origin == RegistryConfigOrigin.Registry));

    private async Task<bool> TryAdoptFromRegistryAsync(CancellationToken cancellationToken)
    {
        var fetched = await TryFetchAsync(cancellationToken);
        if (fetched is null || TryParse(fetched, RegistryConfigOrigin.Registry) is not { } value)
            return false;

        await _localCopy.SaveAsync(Key, fetched, cancellationToken);
        Adopt(new Snapshot(value, RegistryConfigOrigin.Registry, fetched.Version));
        return true;
    }

    private async Task<bool> TryAdoptLocalCopyAsync(CancellationToken cancellationToken)
    {
        var saved = await _localCopy.ReadAsync(Key, cancellationToken);
        if (saved is null || TryParse(saved, RegistryConfigOrigin.LocalCopy) is not { } value)
            return false;

        Adopt(new Snapshot(value, RegistryConfigOrigin.LocalCopy, saved.Version));
        return true;
    }

    /// <summary>A versão Active no Registry, ou <c>null</c> se ele não respondeu ou não tem o item.</summary>
    private async Task<RegistryActiveVersion?> TryFetchAsync(CancellationToken cancellationToken)
    {
        try
        {
            var fetched = await _registry.GetActiveAsync(Key, cancellationToken);
            if (fetched is null)
                _logger.LogWarning("Registry has no active version of {Item}.", Key);
            return fetched;
        }
        catch (Exception exception) when (RegistryApiClient.IsUnavailable(exception, cancellationToken))
        {
            _logger.LogWarning("Registry unavailable for {Item}: {Reason}", Key, exception.Message);
            return null;
        }
    }

    private T? TryParse(RegistryActiveVersion version, RegistryConfigOrigin origin)
    {
        try
        {
            return RegistryContent.Parse<T>(version.Content);
        }
        catch (Exception exception) when (RegistryContent.IsInvalidContent(exception))
        {
            _logger.LogError(exception, "Version {Version} of registry item {Item} from {Origin} is invalid.", version.Version, Key, origin);
            return null;
        }
    }

    private void Adopt(Snapshot snapshot)
    {
        var value = snapshot.Value ?? throw new ArgumentException("Snapshot without a value.", nameof(snapshot));
        var previous = _snapshot;
        _snapshot = snapshot;
        var level = snapshot.Origin == RegistryConfigOrigin.Registry ? LogLevel.Information : LogLevel.Warning;
        _logger.Log(level, "Registry item {Item} in use: version {Version} from {Origin}.", Key, snapshot.Version, snapshot.Origin);
        if (previous.Version != snapshot.Version)
            Notify(new RegistryConfigChange<T>(Key, value, snapshot.Origin, snapshot.Version));
    }

    /// <summary>
    /// A versão já está em uso quando o aviso sai: um observador que falha não desfaz a troca nem impede os outros.
    /// </summary>
    private void Notify(RegistryConfigChange<T> change)
    {
        foreach (var observer in _observers)
        {
            try
            {
                observer.OnChanged(change);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Observer {Observer} failed on version {Version} of registry item {Item}.", observer.GetType().Name, change.Version, Key);
            }
        }
    }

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

    private sealed record Snapshot(T? Value, RegistryConfigOrigin Origin, int? Version);
}
