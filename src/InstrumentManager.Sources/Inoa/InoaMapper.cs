using System.Text.Json;
using InstrumentManager.Domain;

namespace InstrumentManager.Sources.Inoa;

public sealed class InoaMapper : IInstrumentMapper, ICadastralFingerprint
{
    private static readonly string[] DerivativeCategories = ["Option", "Future", "Forward"];
    private static readonly string[] BdrSuffixes = ["32", "33", "34", "35", "36", "39"];

    public string Format => InoaFormats.Json;

    public IEnumerable<MappingResult> Map(RawEnvelope raw, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(raw);
        if (!string.Equals(raw.Format, Format, StringComparison.Ordinal))
            throw new ArgumentException($"Formato {raw.Format} não é {Format}.", nameof(raw));

        using var document = JsonDocument.Parse(raw.Payload);
        var results = new List<MappingResult>();
        foreach (var item in Instruments(document.RootElement))
        {
            var result = TryMapOne(item, raw.ReceivedAt, today);
            if (result is not null)
                results.Add(result);
        }

        return results;
    }

    public string? CadastralHash(ReadOnlyMemory<byte> payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            return InoaNormalizer.CadastralHash(document.RootElement);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // Not JSON, or text that is not valid UTF-16: the batch is still stored, just without a hash.
            return null;
        }
    }

    // The mapping is pure, so any exception comes from the item's data: it rejects the item, not the payload.
    private static MappingResult? TryMapOne(JsonElement item, DateTimeOffset observedAt, DateOnly today)
    {
        try
        {
            return MapOne(item, observedAt, today);
        }
        catch (Exception exception)
        {
            return MappingResult.Discarded(MappingDiscard.Unmapped, $"Erro ao mapear o item: {exception.Message}");
        }
    }

    private static MappingResult? MapOne(JsonElement item, DateTimeOffset observedAt, DateOnly today)
    {
        if (item.ValueKind != JsonValueKind.Object)
            return null;

        var fields = InoaFields.Read(item);
        if (IsDerivative(fields))
            return MappingResult.Discarded(MappingDiscard.Unmapped, "Sem mapeamento para derivativos.");

        var resolution = KindResolver.Resolve(
            fields.CfiCode, fields.AssetCode, fields.Category, fields.DebtType, fields.DebtCategory);
        if (resolution.Kind is null)
            return Refused(resolution, fields.Symbol);

        var kind = Refine(resolution.Kind.Value, fields.Specification, fields.Symbol);
        var claims = new InoaClaimList();
        var identifiers = Identifiers(fields);
        AddCommon(claims, fields, identifiers, kind, today);

        switch (kind)
        {
            case InstrumentKind.Equity or InstrumentKind.Unit or InstrumentKind.BDR:
                AddEquity(claims, fields, kind);
                AddIssuer(claims, fields.Issuer, fund: false);
                break;
            case InstrumentKind.ETF or InstrumentKind.FII:
                claims.Text("sector", fields.SectorCode);
                AddIssuer(claims, fields.Issuer, fund: true);
                break;
            case var _ when kind.IsFixedIncome():
                AddFixedIncome(claims, fields, resolution.FixedIncomeType, today);
                AddIssuer(claims, fields.Issuer, fund: false);
                break;
        }

        var claimSet = new InstrumentClaimSet(kind, identifiers, claims.Build(), observedAt, fields.Issuer, Line(fields, identifiers));
        return MappingResult.Mapped(claimSet);
    }

    // The quarantine keeps only the reason, so it has to name the item.
    private static MappingResult Refused(KindResolution resolution, string? symbol)
    {
        var reason = resolution.Reason ?? "Kind não resolvido.";
        return resolution.Outcome is KindOutcome.Contradiction
            ? MappingResult.Discarded(MappingDiscard.Quarantined, $"{symbol ?? "Item sem símbolo"}: {reason}")
            : MappingResult.Discarded(MappingDiscard.Unmapped, reason);
    }

    private static bool IsDerivative(InoaFields fields)
    {
        // A forward has the CFI of its stock ('E'), so the category has to be read first.
        if (DerivativeCategories.Contains(fields.Category, StringComparer.OrdinalIgnoreCase))
            return true;

        return fields.CfiCode is { Length: > 0 } && char.ToUpperInvariant(fields.CfiCode[0]) is 'O' or 'F';
    }

    private static InstrumentKind Refine(InstrumentKind kind, string? specification, string? symbol)
    {
        if (kind != InstrumentKind.Equity)
            return kind;

        return ShareClassOf(specification, symbol) switch
        {
            ShareClass.UNIT => InstrumentKind.Unit,
            ShareClass.BDR => InstrumentKind.BDR,
            _ => kind,
        };
    }

    private static ShareClass? ShareClassOf(string? specification, string? symbol)
    {
        var token = specification?.Split(' ', 2)[0].ToUpperInvariant();
        var fromSpecification = token switch
        {
            "ON" => ShareClass.ON,
            "PN" or "PNA" or "PNB" => ShareClass.PN,
            "UNIT" => ShareClass.UNIT,
            "BDR" => ShareClass.BDR,
            _ => (ShareClass?)null,
        };
        if (fromSpecification is not null)
            return fromSpecification;
        if (string.IsNullOrEmpty(symbol))
            return null;

        var root = symbol.Length > 1 && symbol[^1] == 'F' ? symbol[..^1] : symbol;
        if (root.EndsWith("11", StringComparison.Ordinal))
            return ShareClass.UNIT;
        if (BdrSuffixes.Any(suffix => root.EndsWith(suffix, StringComparison.Ordinal)))
            return ShareClass.BDR;
        if (root.EndsWith('3'))
            return ShareClass.ON;
        if (root.EndsWith('4'))
            return ShareClass.PN;

        return null;
    }

    private static List<IdentifierRef> Identifiers(InoaFields fields)
    {
        var identifiers = new List<IdentifierRef>();
        if (fields.SecurityId is not null && fields.SecurityIdIssuer is null or "BVMF")
            identifiers.Add(new IdentifierRef(IdentifierType.B3_SECURITY_ID, fields.SecurityId));
        if (fields.CetipCode is not null)
            identifiers.Add(new IdentifierRef(IdentifierType.CETIP_CODE, fields.CetipCode, fields.Exchange));
        if (SelicCode.Compose(fields.SelicCode, fields.MaturityDate) is { } selicCode)
            identifiers.Add(new IdentifierRef(IdentifierType.SELIC_CODE, selicCode));
        if (fields.Isin is not null)
            identifiers.Add(new IdentifierRef(IdentifierType.ISIN, fields.Isin));
        if (fields.Symbol is not null)
            identifiers.Add(new IdentifierRef(IdentifierType.TICKER, fields.Symbol, fields.Exchange));
        if (fields.VendorId is not null)
            identifiers.Add(new IdentifierRef(IdentifierType.VENDOR_ID, fields.VendorId));

        return identifiers;
    }

    // The source keeps every security id a ticker has had, all of them active.
    private static TradingLine? Line(InoaFields fields, List<IdentifierRef> identifiers) =>
        identifiers.Find(identifier => identifier.Type is IdentifierType.B3_SECURITY_ID) is { } securityId
            ? new TradingLine(securityId.Value, fields.ReportDate, fields.TradingStart)
            : null;

    private static void AddCommon(
        InoaClaimList claims,
        InoaFields fields,
        IReadOnlyList<IdentifierRef> identifiers,
        InstrumentKind kind,
        DateOnly today)
    {
        foreach (var identifier in identifiers)
        {
            if (identifier.Type is IdentifierType.VENDOR_ID)
                continue;
            claims.Text($"identifiers.{identifier.Type}", identifier.Value);
        }

        claims.Text("name", fields.Description);
        claims.Text("cfiCode", fields.CfiCode);
        claims.Text("exchange", fields.Exchange);
        claims.Text("currency", fields.Currency);
        claims.Text("status", fields.Status);
        claims.Text("segment", fields.Segment);
        claims.Text("marketClassification", fields.MarketClassification);
        if (!kind.IsFixedIncome())
        {
            claims.Date("issueDate", AcceptIssue(fields.IssueDate, today));
            claims.Date("maturityDate", fields.MaturityDate);
        }
    }

    private static void AddEquity(InoaClaimList claims, InoaFields fields, InstrumentKind kind)
    {
        var shareClass = ShareClassOf(fields.Specification, fields.Symbol);
        if (kind == InstrumentKind.Unit)
            shareClass = ShareClass.UNIT;
        if (kind == InstrumentKind.BDR)
            shareClass = ShareClass.BDR;

        claims.Text("equity.shareClass", shareClass?.ToString());
        claims.Number("equity.lotSize", fields.LotSize);
        claims.Text("equity.market", fields.Exchange);
        claims.Text("equity.sector", fields.SectorCode);
        claims.Text("equity.specification", fields.Specification);
        claims.Text("equity.governanceIndicator", fields.Governance);
        claims.Number("equity.pxDivisor", fields.PxDivisor);
    }

    private static void AddFixedIncome(InoaClaimList claims, InoaFields fields, FixedIncomeType? type, DateOnly today)
    {
        claims.Text("fixedIncome.type", JsonSerializer.SerializeToElement(type).GetString());
        var indexer = KnownIndexer(fields.Indexer);
        claims.Text("fixedIncome.indexer", indexer);
        // A fixed rate has no index to take a percentage of, but the source may still send 100.
        claims.Number("fixedIncome.indexPercent", indexer == nameof(RateIndexer.PRE) ? null : fields.IndexPercent);
        claims.Number("fixedIncome.fixedRate", fields.FixedRate);
        claims.Object("fixedIncome.accrual", Accrual(fields.AccrualType, fields.AccrualDayCount));
        claims.Date("fixedIncome.issueDate", AcceptIssue(fields.IssueDate, today));
        claims.Date("fixedIncome.maturityDate", fields.MaturityDate);
        claims.Number("fixedIncome.nominalValue", fields.NominalValue);
        claims.Flag("fixedIncome.isTradable", fields.IsTradable);
        claims.Text("fixedIncome.earlyTermination", fields.EarlyTermination);
        claims.Flag("fixedIncome.isBankIssued", fields.IsBankIssued);
        claims.Flag("fixedIncome.isConfirmed", fields.IsConfirmed);
        claims.Object("fixedIncome.taxExemptions", Tax(fields));
    }

    private static void AddIssuer(InoaClaimList claims, NormalizedIssuer? issuer, bool fund)
    {
        if (issuer is null)
            return;

        claims.Text(fund ? "fund.cnpj" : "issuer.cnpj", issuer.Cnpj);
        claims.Text(fund ? "fund.name" : "issuer.name", issuer.Name);
        claims.Text("issuer.code", issuer.Code);
        claims.Text("issuer.country", issuer.Country);
    }

    private static DateOnly? AcceptIssue(DateOnly? issueDate, DateOnly today)
    {
        if (issueDate is null || InoaNormalizer.IsFutureIssue(issueDate.Value, today))
            return null;

        return issueDate;
    }

    private static string? KnownIndexer(string? indexer)
    {
        if (indexer is null)
            return null;

        return indexer.ToUpperInvariant() switch
        {
            "PRE" or "PREFIXED" or "PREFIXADO" => nameof(RateIndexer.PRE),
            "CDI" or "IPCA" or "SELIC" => indexer.ToUpperInvariant(),
            _ => null,
        };
    }

    private static JsonElement? Accrual(string? compounding, string? dayCount)
    {
        var knownCompounding = compounding?.ToUpperInvariant() switch
        {
            "COMPOUND" => "Compound",
            "SIMPLE" => "Simple",
            _ => null,
        };
        // Plain calendar days say nothing about the base, so it stays out.
        (string? knownDayCount, int? dayCountBase) = dayCount?.ToUpperInvariant() switch
        {
            "BUSINESSDAYS" => ("BusinessDays", AccrualConvention.BusinessDayBase),
            "ACTUAL360" => ("CalendarDays", AccrualConvention.Actual360Base),
            "CALENDARDAYS" => ("CalendarDays", null),
            _ => ((string?)null, (int?)null),
        };
        if (knownCompounding is null && knownDayCount is null)
            return null;

        var payload = new Dictionary<string, object?>();
        if (knownCompounding is not null)
            payload["compounding"] = knownCompounding;
        if (knownDayCount is not null)
            payload["dayCount"] = knownDayCount;
        if (dayCountBase is not null)
            payload["dayCountBase"] = dayCountBase;

        return JsonSerializer.SerializeToElement(payload);
    }

    private static JsonElement? Tax(InoaFields fields)
    {
        if (fields.NaturalPersonIncomeTaxExempt is null
            && fields.LegalEntityIncomeTaxExempt is null
            && fields.NaturalPersonIofExempt is null
            && fields.LegalEntityIofExempt is null)
            return null;

        return JsonSerializer.SerializeToElement(new Dictionary<string, bool>
        {
            ["pfIncome"] = fields.NaturalPersonIncomeTaxExempt ?? false,
            ["pjIncome"] = fields.LegalEntityIncomeTaxExempt ?? false,
            ["pfIof"] = fields.NaturalPersonIofExempt ?? false,
            ["pjIof"] = fields.LegalEntityIofExempt ?? false,
        });
    }

    private static IEnumerable<JsonElement> Instruments(JsonElement payload)
    {
        if (payload.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in payload.EnumerateArray())
                yield return item;
            yield break;
        }

        yield return payload;
    }
}
