using System.Text.Json;
using InstrumentManager.Admin.Api.Persistence;
using InstrumentManager.Admin.Api.Registry;
using InstrumentManager.Registry.Client;
using Npgsql;

namespace InstrumentManager.Api;

/// <summary>O Registry lido do próprio processo, sem HTTP nem credencial.</summary>
public sealed class InProcessRegistryReader(RegistryStore store) : IRegistryReader
{
    public async Task<RegistryActiveVersion?> GetActiveAsync(RegistryItemKey key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        try
        {
            var active = await store.GetActiveAsync(Enum.Parse<RegistryItemKind>(key.Kind), key.Key, cancellationToken);
            if (active is null)
                return null;

            using var content = JsonDocument.Parse(active.Content);
            return new RegistryActiveVersion(active.Number, content.RootElement.Clone());
        }
        catch (NpgsqlException exception)
        {
            throw new RegistryUnavailableException(exception);
        }
    }

    public async Task<IReadOnlyList<string>> ListActiveKeysAsync(string kind, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        try
        {
            var itemKind = Enum.Parse<RegistryItemKind>(kind);
            return (await store.ListItemsAsync(cancellationToken))
                .Where(item => item.Kind == itemKind && item.ActiveVersion is not null)
                .Select(item => item.Key)
                .ToArray();
        }
        catch (NpgsqlException exception)
        {
            throw new RegistryUnavailableException(exception);
        }
    }
}
