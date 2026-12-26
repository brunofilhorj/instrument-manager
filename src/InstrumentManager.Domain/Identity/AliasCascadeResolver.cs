namespace InstrumentManager.Domain;

public static class AliasCascadeResolver
{
    private static readonly CascadeStep[] Standard =
    [
        CascadeStep.VendorId,
        CascadeStep.Line,
        CascadeStep.Isin,
        CascadeStep.Ticker,
        CascadeStep.SyntheticHash,
    ];

    private static readonly IdentifierType[] LineTypes =
    [
        IdentifierType.B3_SECURITY_ID,
        IdentifierType.CETIP_CODE,
        IdentifierType.SELIC_CODE,
        IdentifierType.CVM_CNPJ_SUBCLASS,
        IdentifierType.ANBIMA_CODE,
    ];

    public static IReadOnlyList<CascadeStep> Steps(InstrumentKind kind) => kind switch
    {
        InstrumentKind.Equity => Standard,
        InstrumentKind.Unit => Standard,
        InstrumentKind.BDR => Standard,
        InstrumentKind.FII => Standard,
        InstrumentKind.ETF => Standard,
        InstrumentKind.CDB => Standard,
        InstrumentKind.LF => Standard,
        InstrumentKind.LCI => Standard,
        InstrumentKind.LCA => Standard,
        InstrumentKind.LCD => Standard,
        InstrumentKind.CRI => Standard,
        InstrumentKind.CRA => Standard,
        InstrumentKind.Debenture => Standard,
        InstrumentKind.GovernmentBond => Standard,
        InstrumentKind.Fund => Standard,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Classe sem cascata."),
    };

    public static CascadeResolution Resolve(
        InstrumentKind kind,
        IReadOnlyList<NormalizedIdentifier> incoming,
        IReadOnlyList<AliasCandidate> known,
        string? segment = null,
        string? market = null) =>
        // Título de renda fixa pode ter várias linhas com o mesmo ISIN e mercado: ticker diferente não diz nada.
        Resolve(Steps(kind), incoming, known, segment, kind.IsFixedIncome() ? null : market);

    /// <summary>
    /// Resolve uma referência que só traz identificadores, sem a classe, pela cascata padrão. Ticker desconhecido
    /// não casa só pelo ISIN: o ISIN é do papel, e o dado da linha que falta cairia na linha irmã.
    /// </summary>
    public static CascadeResolution ResolveReference(
        IReadOnlyList<NormalizedIdentifier> incoming,
        IReadOnlyList<AliasCandidate> known)
    {
        var resolution = Resolve(Standard, incoming, known, segment: null, market: null);
        if (!resolution.IsMatch || !incoming.Any(identifier => identifier.Type == IdentifierType.TICKER))
            return resolution;

        var identifiesLine = VendorIds(incoming, known).Count > 0
            || Current(known, LineTypes, incoming).Count > 0
            || LineLevel(incoming, known).Count > 0;
        return identifiesLine ? resolution : CascadeResolution.None();
    }

    private static CascadeResolution Resolve(
        IReadOnlyList<CascadeStep> steps,
        IReadOnlyList<NormalizedIdentifier> incoming,
        IReadOnlyList<AliasCandidate> known,
        string? segment,
        string? market)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        ArgumentNullException.ThrowIfNull(known);

        incoming = WithoutFormerTickers(incoming, known);
        var marketSegment = string.IsNullOrWhiteSpace(segment) ? null : segment.Trim();
        var hasLineIdentifier = incoming.Any(identifier => LineTypes.Contains(identifier.Type));
        Guid? chosen = null;

        foreach (var step in steps)
        {
            var vote = Vote(step, incoming, known, marketSegment);
            if (step == CascadeStep.Line && hasLineIdentifier && !vote.Contradiction && vote.InstrumentIds.Count == 0)
            {
                // O identificador de linha não existe. O ISIN aponta o papel, não a linha irmã.
                var occupied = LineLevel(incoming, known);
                if (occupied.Count == 0)
                {
                    var siblings = SameIsinAndMarket(incoming, known, market);
                    return siblings.Count == 0
                        ? CascadeResolution.None()
                        : Conflict(
                            siblings,
                            "Ticker novo com o ISIN e o mercado de outro instrumento: possível troca de ticker.",
                            // Com o id do fornecedor já em uso, criar outro instrumento bateria no dono dele.
                            canBeNew: chosen is null);
                }

                if (!IsRenumbered(incoming, known, occupied))
                    return Conflict(occupied, "Identificador de linha novo discorda de um alias já resolvido.");

                if (!MarketAllows(occupied[0], market, known))
                    return Conflict(occupied, "Identificador de linha novo com o ticker e o ISIN de um instrumento de outro mercado.");

                vote = TierVote.Of(occupied);
            }

            if (vote.Contradiction)
                return Conflict(vote.InstrumentIds, "ISIN não combina com o ticker ou o segmento informados.");

            if (vote.InstrumentIds.Count == 0)
                continue;

            if (chosen is null)
            {
                if (vote.InstrumentIds.Count > 1)
                    return Conflict(vote.InstrumentIds, Ambiguous(step));

                chosen = vote.InstrumentIds[0];
                continue;
            }

            if (!vote.InstrumentIds.Contains(chosen.Value))
                return Conflict([chosen.Value, .. vote.InstrumentIds], "Identificadores apontam para instrumentos diferentes.");
        }

        return chosen is Guid instrumentId
            ? CascadeResolution.Match(instrumentId)
            : CascadeResolution.None();
    }

    /// <summary>
    /// A fonte reenvia a linha antiga com o ticker que o instrumento já perdeu. A linha diz qual é o instrumento, e o
    /// ticker antigo não conta: pode até ser de outro instrumento hoje.
    /// </summary>
    private static IReadOnlyList<NormalizedIdentifier> WithoutFormerTickers(
        IReadOnlyList<NormalizedIdentifier> incoming,
        IReadOnlyList<AliasCandidate> known)
    {
        var owners = Current(known, LineTypes, incoming);
        if (owners.Count != 1)
            return incoming;

        var tickers = known
            .Where(alias => alias.InstrumentId == owners[0] && alias.Type == IdentifierType.TICKER)
            .ToLookup(alias => alias.Value, StringComparer.Ordinal);
        return incoming
            .Where(identifier => identifier.Type != IdentifierType.TICKER
                || !tickers.Contains(identifier.Value)
                || tickers[identifier.Value].Any(alias => alias.ValidTo is null))
            .ToArray();
    }

    /// <summary>
    /// A bolsa troca o securityID da mesma linha. Ticker e ISIN iguais aos do instrumento bastam para reconhecê-la.
    /// Os outros códigos de linha não mudam: um valor novo continua sendo conflito.
    /// </summary>
    private static bool IsRenumbered(
        IReadOnlyList<NormalizedIdentifier> incoming,
        IReadOnlyList<AliasCandidate> known,
        IReadOnlyList<Guid> occupied) =>
        occupied.Count == 1
        && incoming.All(identifier => identifier.Type == IdentifierType.B3_SECURITY_ID || !LineTypes.Contains(identifier.Type))
        && Tickers(incoming, known).Contains(occupied[0])
        && Current(known, [IdentifierType.ISIN], incoming).Contains(occupied[0]);

    /// <summary>
    /// ENBR3 e ENBR3F dividem o ISIN, mas em mercados diferentes. No mesmo mercado, outro ticker sugere que a bolsa
    /// trocou o código, e só o curador pode dizer se é o mesmo instrumento.
    /// </summary>
    private static IReadOnlyList<Guid> SameIsinAndMarket(
        IReadOnlyList<NormalizedIdentifier> incoming,
        IReadOnlyList<AliasCandidate> known,
        string? market)
    {
        if (string.IsNullOrWhiteSpace(market) || incoming.All(identifier => identifier.Type != IdentifierType.TICKER))
            return [];

        return Current(known, [IdentifierType.ISIN], incoming)
            .Where(instrumentId => known.Any(alias =>
                alias.InstrumentId == instrumentId
                && alias.Type == IdentifierType.TICKER
                && alias.ValidTo is null
                && string.Equals(alias.Market, market.Trim(), StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }

    private static TierVote Vote(
        CascadeStep step,
        IReadOnlyList<NormalizedIdentifier> incoming,
        IReadOnlyList<AliasCandidate> known,
        string? segment) => step switch
        {
            CascadeStep.VendorId => TierVote.Of(VendorIds(incoming, known)),
            CascadeStep.Line => TierVote.Of(Current(known, LineTypes, incoming)),
            CascadeStep.Isin => Isin(incoming, known, segment),
            CascadeStep.Ticker => TierVote.Of(Tickers(incoming, known)),
            CascadeStep.SyntheticHash => TierVote.Of(Current(known, [IdentifierType.SYNTHETIC_HASH], incoming)),
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Passo de cascata desconhecido."),
        };

    private static IReadOnlyList<Guid> VendorIds(
        IReadOnlyList<NormalizedIdentifier> incoming,
        IReadOnlyList<AliasCandidate> known)
    {
        var vendorIds = incoming.Where(identifier => identifier.Type == IdentifierType.VENDOR_ID).ToArray();
        if (vendorIds.Length == 0)
            return [];

        return known
            .Where(alias => alias.ValidTo is null
                && alias.Type == IdentifierType.VENDOR_ID
                && vendorIds.Any(identifier =>
                    string.Equals(alias.Value, identifier.Value, StringComparison.Ordinal)
                    && string.Equals(alias.SourceSystem, identifier.SourceSystem, StringComparison.OrdinalIgnoreCase)))
            .Select(alias => alias.InstrumentId)
            .Distinct()
            .ToArray();
    }

    private static TierVote Isin(
        IReadOnlyList<NormalizedIdentifier> incoming,
        IReadOnlyList<AliasCandidate> known,
        string? segment)
    {
        var lines = Current(known, [IdentifierType.ISIN], incoming);
        if (lines.Count <= 1)
            return TierVote.Of(lines);

        var tickers = incoming.Where(identifier => identifier.Type == IdentifierType.TICKER).ToArray();
        if (tickers.Length == 0 && segment is null)
            return TierVote.Of(lines);

        var narrowed = lines
            .Where(instrumentId =>
                (tickers.Length == 0 || tickers.Any(ticker => HasTicker(instrumentId, ticker, known)))
                && (segment is null || SegmentAllows(instrumentId, segment, known)))
            .ToArray();

        return narrowed.Length == 0
            ? TierVote.Rejected(lines)
            : TierVote.Of(narrowed);
    }

    private static IReadOnlyList<Guid> Current(
        IReadOnlyList<AliasCandidate> known,
        IReadOnlyList<IdentifierType> types,
        IReadOnlyList<NormalizedIdentifier> incoming)
    {
        var values = incoming
            .Where(identifier => types.Contains(identifier.Type))
            .Select(identifier => identifier.Value)
            .ToHashSet(StringComparer.Ordinal);

        if (values.Count == 0)
            return [];

        return known
            .Where(alias => alias.ValidTo is null && types.Contains(alias.Type) && values.Contains(alias.Value))
            .Select(alias => alias.InstrumentId)
            .Distinct()
            .ToArray();
    }

    private static IReadOnlyList<Guid> LineLevel(
        IReadOnlyList<NormalizedIdentifier> incoming,
        IReadOnlyList<AliasCandidate> known)
    {
        var ticker = Tickers(incoming, known);
        var hash = Current(known, [IdentifierType.SYNTHETIC_HASH], incoming);
        return ticker.Concat(hash).Distinct().ToArray();
    }

    private static IReadOnlyList<Guid> Tickers(
        IReadOnlyList<NormalizedIdentifier> incoming,
        IReadOnlyList<AliasCandidate> known)
    {
        var tickers = incoming.Where(identifier => identifier.Type == IdentifierType.TICKER).ToArray();
        if (tickers.Length == 0)
            return [];

        return known
            .Where(alias => alias.Type == IdentifierType.TICKER && tickers.Any(ticker => TickerMatches(alias, ticker)))
            .Select(alias => alias.InstrumentId)
            .Distinct()
            .ToArray();
    }

    private static bool HasTicker(Guid instrumentId, NormalizedIdentifier ticker, IReadOnlyList<AliasCandidate> known) =>
        known.Any(alias =>
            alias.InstrumentId == instrumentId
            && alias.Type == IdentifierType.TICKER
            && TickerMatches(alias, ticker));

    private static bool TickerMatches(AliasCandidate known, NormalizedIdentifier incoming) =>
        string.Equals(known.Value, incoming.Value, StringComparison.Ordinal)
        && VenueAllows(known.Venue, incoming.Venue)
        && PeriodAllows(known, incoming);

    private static bool VenueAllows(string? known, string? incoming)
    {
        if (known is null || incoming is null)
            return true;

        return string.Equals(known, incoming.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool PeriodAllows(AliasCandidate known, NormalizedIdentifier incoming)
    {
        if (incoming.ValidFrom is null && incoming.ValidTo is null)
            return known.ValidTo is null;

        if (known.ValidTo is DateOnly knownEnd && incoming.ValidFrom is DateOnly incomingStart && knownEnd < incomingStart)
            return false;

        if (incoming.ValidTo is DateOnly incomingEnd && known.ValidFrom is DateOnly knownStart && incomingEnd < knownStart)
            return false;

        return true;
    }

    private static bool SegmentAllows(Guid instrumentId, string segment, IReadOnlyList<AliasCandidate> known)
    {
        var recorded = known
            .Where(alias => alias.InstrumentId == instrumentId && alias.Segment is not null)
            .Select(alias => alias.Segment!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return recorded.Length == 0
            || recorded.Any(value => string.Equals(value, segment, StringComparison.OrdinalIgnoreCase));
    }

    private static bool MarketAllows(Guid instrumentId, string? market, IReadOnlyList<AliasCandidate> known)
    {
        // Sem o mercado de um dos lados não há o que comparar.
        if (string.IsNullOrWhiteSpace(market))
            return true;

        return known
            .Where(alias => alias.InstrumentId == instrumentId && alias.Market is not null)
            .All(alias => string.Equals(alias.Market, market.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static string Ambiguous(CascadeStep step) => step switch
    {
        CascadeStep.Line => "Identificadores de linha apontam para instrumentos diferentes.",
        CascadeStep.Isin => "ISIN compartilhado sem ticker ou segmento para escolher a linha.",
        CascadeStep.Ticker => "Ticker aponta para instrumentos diferentes.",
        CascadeStep.SyntheticHash => "Hash sintético aponta para instrumentos diferentes.",
        _ => "Identificadores apontam para instrumentos diferentes.",
    };

    private static CascadeResolution Conflict(IReadOnlyList<Guid> instrumentIds, string reason, bool canBeNew = false) =>
        CascadeResolution.Conflict(instrumentIds.Distinct().ToArray(), reason, canBeNew);

    private readonly record struct TierVote(bool Contradiction, IReadOnlyList<Guid> InstrumentIds)
    {
        public static TierVote Of(IReadOnlyList<Guid> instrumentIds) => new(false, instrumentIds);

        public static TierVote Rejected(IReadOnlyList<Guid> instrumentIds) => new(true, instrumentIds);
    }
}
