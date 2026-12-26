using System.Diagnostics.Metrics;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using Npgsql;

namespace InstrumentManager.Normalizer.Identity;

public sealed class IdentityResolver(NpgsqlDataSource dataSource, IAliasCache cache, TimeProvider time)
{
    private static readonly Meter Meter = new("InstrumentManager.Normalizer");
    private static readonly Counter<long> AliasesIgnored = Meter.CreateCounter<long>(
        "normalizer.aliases.ignored",
        description: "New identifiers not added to the instrument because the source profile does not allow their type.");

    private readonly IdentityStore _store = new(dataSource);

    public Task<Guid> QuarantineAsync(
        SourceProfile source,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return _store.QuarantineAsync(source, reason, [], time.GetUtcNow(), null, [], cancellationToken);
    }

    public async Task<IdentityDecision> ResolveAsync(
        IdentityRequest request,
        SourceProfile source,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(time);

        var identifiers = ScopedTo(source, WithIsin(request, source));
        if (identifiers.Count == 0)
            throw new ArgumentException("A resolução precisa de ao menos um identificador.", nameof(request));

        var raced = false;
        while (true)
        {
            var known = await LoadAsync(identifiers, cancellationToken);
            var resolution = AliasCascadeResolver.Resolve(request.Kind, identifiers, known, request.Segment, request.Market);

            var isNew = resolution.CanBeNew
                && await _store.IsDecidedAsNewAsync(source, identifiers, resolution.InstrumentIds, cancellationToken);
            if (resolution.IsConflict && !isNew)
            {
                var quarantineId = await _store.QuarantineAsync(
                    source,
                    resolution.Reason!,
                    resolution.InstrumentIds,
                    time.GetUtcNow(),
                    request.Kind,
                    identifiers,
                    cancellationToken,
                    request.Name,
                    resolution.CanBeNew);
                return new IdentityDecision.Quarantined(quarantineId, resolution.Reason!, resolution.InstrumentIds);
            }

            if (resolution.IsMatch)
                return await LinkAsync(source, request.Kind, request.Name, identifiers, known, resolution.InstrumentId!.Value, cancellationToken);

            if (!source.CanCreateInstruments)
                return new IdentityDecision.Unresolved();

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

    /// <summary>
    /// Finds the instrument a reference cites, without knowing its class. It never creates one. Identifiers that
    /// disagree, or an ISIN with more than one line, go to quarantine.
    /// </summary>
    /// <param name="subject">What cites the instrument, for the curator to find it.</param>
    public async Task<ReferenceMatch> FindReferenceAsync(
        IReadOnlyList<NormalizedIdentifier> reference,
        SourceProfile source,
        string subject,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(source);

        var identifiers = ScopedTo(source, reference);
        var resolution = AliasCascadeResolver.ResolveReference(identifiers, await LoadAsync(identifiers, cancellationToken));
        if (resolution.IsConflict)
        {
            await _store.QuarantineAsync(
                source,
                $"{resolution.Reason} Enriquecimento {subject}.",
                resolution.InstrumentIds,
                time.GetUtcNow(),
                kind: null,
                identifiers,
                cancellationToken);
            return new ReferenceMatch.Quarantined();
        }

        return resolution.InstrumentId is { } instrumentId
            ? new ReferenceMatch.Found(instrumentId, await _store.KindOfAsync(instrumentId, cancellationToken))
            : new ReferenceMatch.NotFound();
    }

    /// <summary>Adds to the instrument the identifiers of the reference that the source profile allows.</summary>
    public async Task<ReferenceMatch> LinkReferenceAsync(
        IReadOnlyList<NormalizedIdentifier> reference,
        SourceProfile source,
        ReferenceMatch.Found found,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(found);

        var identifiers = ScopedTo(source, reference);
        var known = await LoadAsync(identifiers, cancellationToken);
        return await LinkAsync(source, found.Kind, name: null, identifiers, known, found.InstrumentId, cancellationToken)
            is IdentityDecision.Resolved
            ? found
            : new ReferenceMatch.Quarantined();
    }

    /// <summary>
    /// Makes the line the current one of the instrument for the source, unless a newer one already is.
    /// </summary>
    /// <returns>False when the line is superseded: its data must not reach the record.</returns>
    public Task<bool> TakeLineAsync(
        Guid instrumentId,
        SourceProfile source,
        TradingLine line,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(line);
        return _store.TakeLineAsync(instrumentId, source.SourceId, line, cancellationToken);
    }

    /// <summary>Drops what the cache knows about the identifiers, for the next search to read the database.</summary>
    public Task ForgetAsync(IReadOnlyList<NormalizedIdentifier> identifiers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identifiers);
        return InvalidateAsync(identifiers, cancellationToken);
    }

    /// <summary>A vendor id only means something inside the source that gave it.</summary>
    private static List<NormalizedIdentifier> ScopedTo(SourceProfile source, IEnumerable<NormalizedIdentifier> identifiers) =>
        identifiers
            .Select(identifier => identifier.Type == IdentifierType.VENDOR_ID
                ? identifier with { SourceSystem = source.SourceId }
                : identifier)
            .ToList();

    private async Task<IdentityDecision> LinkAsync(
        SourceProfile source,
        InstrumentKind kind,
        string? name,
        IReadOnlyList<NormalizedIdentifier> identifiers,
        IReadOnlyList<AliasCandidate> known,
        Guid instrumentId,
        CancellationToken cancellationToken)
    {
        var allowed = identifiers.Where(identifier => source.CanAddAlias(identifier.Type)).ToArray();
        CountIgnored(source, identifiers.Except(allowed), known, instrumentId);
        if (allowed.Length == 0)
            return new IdentityDecision.Resolved(instrumentId, Created: false);

        try
        {
            await _store.AddAliasesAsync(source, instrumentId, allowed, cancellationToken);
            await InvalidateAsync(allowed, cancellationToken);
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
                kind,
                identifiers,
                cancellationToken,
                name);
            return new IdentityDecision.Quarantined(quarantineId, reason, [instrumentId]);
        }
    }

    /// <summary>Only identifiers the instrument does not have yet: the others lost nothing.</summary>
    private static void CountIgnored(
        SourceProfile source,
        IEnumerable<NormalizedIdentifier> refused,
        IReadOnlyList<AliasCandidate> known,
        Guid instrumentId)
    {
        foreach (var identifier in refused)
        {
            var exists = known.Any(alias => alias.InstrumentId == instrumentId
                && alias.ValidTo is null
                && alias.Type == identifier.Type
                && alias.Value == identifier.Value);
            if (!exists)
            {
                AliasesIgnored.Add(
                    1,
                    new KeyValuePair<string, object?>("source.id", source.SourceId),
                    new KeyValuePair<string, object?>("alias.type", identifier.Type.ToString()));
            }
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

    private static List<NormalizedIdentifier> WithIsin(IdentityRequest request, SourceProfile source)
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
                source.SourceId,
                null,
                null,
                null));
        }

        return identifiers;
    }
}
