using InstrumentManager.Domain;
using Npgsql;

namespace InstrumentManager.Normalizer.Identity;

public sealed class IdentityResolver(NpgsqlDataSource dataSource, IAliasCache cache, TimeProvider time)
{
    private readonly IdentityStore _store = new(dataSource);

    public Task<IdentityDecision> ResolveAsync(
        IdentityRequest request,
        CancellationToken cancellationToken = default) =>
        ResolveAsync(request, SourceCapabilities.Inoa, cancellationToken);

    public Task<Guid> QuarantineAsync(
        SourceCapabilities source,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return _store.QuarantineAsync(source, reason, [], time.GetUtcNow(), null, [], cancellationToken);
    }

    public async Task<IdentityDecision> ResolveAsync(
        IdentityRequest request,
        SourceCapabilities source,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(time);

        var identifiers = WithIsin(request, source)
            .Select(identifier => identifier.Type == IdentifierType.VENDOR_ID
                ? identifier with { SourceSystem = source.SourceSystem }
                : identifier)
            .ToList();
        if (identifiers.Count == 0)
            throw new ArgumentException("A resolução precisa de ao menos um identificador.", nameof(request));

        var raced = false;
        while (true)
        {
            var known = await LoadAsync(identifiers, cancellationToken);
            var resolution = AliasCascadeResolver.Resolve(request.Kind, identifiers, known, request.Segment);

            if (resolution.IsConflict)
            {
                var quarantineId = await _store.QuarantineAsync(
                    source,
                    resolution.Reason!,
                    resolution.InstrumentIds,
                    time.GetUtcNow(),
                    request.Kind,
                    identifiers,
                    cancellationToken,
                    request.Name);
                return new IdentityDecision.Quarantined(quarantineId, resolution.Reason!, resolution.InstrumentIds);
            }

            if (resolution.IsMatch)
                return await LinkAsync(source, request, identifiers, resolution.InstrumentId!.Value, cancellationToken);

            if (!source.CanCreateInstruments)
            {
                var pendingId = await _store.PendAsync(source, request, identifiers, time.GetUtcNow(), cancellationToken);
                return new IdentityDecision.Unresolved(pendingId);
            }

            try
            {
                var instrumentId = await _store.CreateAsync(source, request, identifiers, cancellationToken);
                await InvalidateAsync(identifiers, cancellationToken);
                return new IdentityDecision.Resolved(instrumentId, Created: true);
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation && !raced)
            {
                // O índice único segurou a corrida. A próxima volta acha o instrumento que ganhou.
                raced = true;
                await InvalidateAsync(identifiers, cancellationToken);
            }
        }
    }

    private async Task<IdentityDecision> LinkAsync(
        SourceCapabilities source,
        IdentityRequest request,
        IReadOnlyList<NormalizedIdentifier> identifiers,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        if (!source.CanAddAliases)
            return new IdentityDecision.Resolved(instrumentId, Created: false);

        try
        {
            await _store.AddAliasesAsync(source, instrumentId, identifiers, cancellationToken);
            await InvalidateAsync(identifiers, cancellationToken);
            return new IdentityDecision.Resolved(instrumentId, Created: false);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            await InvalidateAsync(identifiers, cancellationToken);
            var reason = "Alias já pertence a outro instrumento.";
            var quarantineId = await _store.QuarantineAsync(
                source,
                reason,
                [instrumentId],
                time.GetUtcNow(),
                request.Kind,
                identifiers,
                cancellationToken,
                request.Name);
            return new IdentityDecision.Quarantined(quarantineId, reason, [instrumentId]);
        }
    }

    private async Task<IReadOnlyList<AliasCandidate>> LoadAsync(
        IReadOnlyList<NormalizedIdentifier> identifiers,
        CancellationToken cancellationToken)
    {
        var keys = identifiers
            .GroupBy(identifier => (identifier.Type, identifier.Value))
            .Select(group => group.First())
            .ToArray();

        var slices = new List<IReadOnlyList<AliasCandidate>>();
        var complete = true;
        foreach (var key in keys)
        {
            var hit = await cache.ReadAsync(key.Type, key.Value, cancellationToken);
            if (hit is null)
            {
                complete = false;
                break;
            }

            slices.Add(hit);
        }

        if (complete)
        {
            return slices
                .SelectMany(aliases => aliases)
                .DistinctBy(alias => (alias.InstrumentId, alias.Type, alias.Value, alias.ValidFrom, alias.ValidTo, alias.SourceSystem))
                .ToArray();
        }

        var loaded = await _store.FindAsync(keys, cancellationToken);
        foreach (var key in keys)
        {
            var related = loaded
                .Where(alias => alias.Type == key.Type && alias.Value == key.Value)
                .Select(alias => alias.InstrumentId)
                .ToHashSet();
            var slice = loaded.Where(alias => related.Contains(alias.InstrumentId)).ToArray();
            await cache.WriteAsync(key.Type, key.Value, slice, cancellationToken);
        }

        return loaded;
    }

    private async Task InvalidateAsync(
        IReadOnlyList<NormalizedIdentifier> identifiers,
        CancellationToken cancellationToken)
    {
        foreach (var identifier in identifiers)
            await cache.InvalidateAsync(identifier.Type, identifier.Value, cancellationToken);
    }

    private static List<NormalizedIdentifier> WithIsin(IdentityRequest request, SourceCapabilities source)
    {
        var identifiers = request.Identifiers.ToList();
        if (request.Isin is null)
            return identifiers;

        var listed = identifiers.Any(identifier =>
            identifier.Type == IdentifierType.ISIN
            && string.Equals(identifier.Value, request.Isin, StringComparison.Ordinal));
        if (!listed)
        {
            identifiers.Add(new NormalizedIdentifier(
                IdentifierType.ISIN,
                request.Isin,
                source.SourceSystem,
                null,
                null,
                null));
        }

        return identifiers;
    }
}
