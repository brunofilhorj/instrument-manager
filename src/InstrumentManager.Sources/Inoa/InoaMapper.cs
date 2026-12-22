using System.Runtime.CompilerServices;
using System.Text.Json;
using InstrumentManager.Domain;

namespace InstrumentManager.Sources.Inoa;

public sealed class InoaMapper : IInstrumentMapper
{
    private static readonly string[] BdrSuffixes = ["32", "33", "34", "35", "36", "39"];

    private readonly TimeProvider _time;

    public InoaMapper(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public string Format => InoaFormats.Json;

    public IAsyncEnumerable<InstrumentClaimSet> MapAsync(RawEnvelope raw, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(raw);
        cancellationToken.ThrowIfCancellationRequested();
        return Enumerate(Map(raw), cancellationToken);
    }

    public IReadOnlyList<InstrumentClaimSet> Map(RawEnvelope raw) =>
        ClaimSets(MapResults(raw));

    public IReadOnlyList<InoaMapResult> MapResults(RawEnvelope raw)
    {
        using var document = Open(raw);
        var today = DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime);
        return MapResults(document.RootElement, raw.ReceivedAt, today);
    }

    public static IReadOnlyList<InstrumentClaimSet> Map(JsonElement payload, DateTimeOffset observedAt, DateOnly today) =>
        ClaimSets(MapResults(payload, observedAt, today));

    public static IReadOnlyList<InoaMapResult> MapResults(JsonElement payload, DateTimeOffset observedAt, DateOnly today)
    {
        var results = new List<InoaMapResult>();
        foreach (var item in Instruments(payload))
        {
            var result = TryMapOne(item, observedAt, today);
            if (result is not null)
                results.Add(result);
        }

        return results;
    }

    private JsonDocument Open(RawEnvelope raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        if (!string.Equals(raw.Format, Format, StringComparison.Ordinal))
            throw new ArgumentException($"Formato {raw.Format} não é {Format}.", nameof(raw));

        return JsonDocument.Parse(raw.Payload);
    }

    private static IReadOnlyList<InstrumentClaimSet> ClaimSets(IReadOnlyList<InoaMapResult> results)
    {
        var sets = new List<InstrumentClaimSet>(results.Count);
        foreach (var result in results)
        {
            if (result.ClaimSet is not null)
                sets.Add(result.ClaimSet);
        }

        return sets;
    }

    // The mapping is pure, so any exception comes from the item's data: it rejects the item, not the payload.
    private static InoaMapResult? TryMapOne(JsonElement item, DateTimeOffset observedAt, DateOnly today)
    {
        try
        {
            return MapOne(item, observedAt, today);
        }
        catch (Exception exception)
        {
            return InoaMapResult.Unresolved($"Erro ao mapear o item: {exception.Message}");
        }
    }

    private static InoaMapResult? MapOne(JsonElement item, DateTimeOffset observedAt, DateOnly today)
    {
        if (item.ValueKind != JsonValueKind.Object)
            return null;

        var fields = InoaFields.Read(item);
        if (IsDerivative(fields))
            return InoaMapResult.Unresolved("Sem mapeamento para derivativos.");

        var resolution = KindResolver.Resolve(fields.CfiCode, fields.AssetCode, fields.Category);
        if (resolution.Kind is null)
            return InoaMapResult.Unresolved(resolution.Conflict ?? "Kind não resolvido.");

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
            case InstrumentKind.CDB:
                AddFixedIncome(claims, fields, today);
                AddIssuer(claims, fields.Issuer, fund: false);
                break;
        }

        var claimSet = new InstrumentClaimSet(kind, identifiers, claims.Build(), observedAt, Prices: null, fields.Issuer);
        return InoaMapResult.Mapped(claimSet);
    }

    private static bool IsDerivative(InoaFields fields)
    {
        if (fields.Category is not null
            && (fields.Category.Equals("Option", StringComparison.OrdinalIgnoreCase)
                || fields.Category.Equals("Future", StringComparison.OrdinalIgnoreCase)))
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
        if (fields.SelicCode is not null)
            identifiers.Add(new IdentifierRef(IdentifierType.SELIC_CODE, fields.SelicCode));
        if (fields.Isin is not null)
            identifiers.Add(new IdentifierRef(IdentifierType.ISIN, fields.Isin));
        if (fields.Symbol is not null)
            identifiers.Add(new IdentifierRef(IdentifierType.TICKER, fields.Symbol, fields.Exchange));
        if (fields.VendorId is not null)
            identifiers.Add(new IdentifierRef(IdentifierType.VENDOR_ID, fields.VendorId));

        return identifiers;
    }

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
        if (kind != InstrumentKind.CDB)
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

    private static void AddFixedIncome(InoaClaimList claims, InoaFields fields, DateOnly today)
    {
        claims.Text("fixedIncome.type", fields.FixedIncomeType);
        claims.Text("fixedIncome.indexer", KnownIndexer(fields.Indexer));
        claims.Number("fixedIncome.indexPercent", fields.IndexPercent);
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
            "PRE" or "CDI" or "IPCA" or "SELIC" => indexer.ToUpperInvariant(),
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
        var knownDayCount = dayCount?.ToUpperInvariant() switch
        {
            "BUSINESSDAYS" => "BusinessDays",
            "CALENDARDAYS" => "CalendarDays",
            _ => null,
        };
        if (knownCompounding is null && knownDayCount is null)
            return null;

        var payload = new Dictionary<string, object?>();
        if (knownCompounding is not null)
            payload["compounding"] = knownCompounding;
        if (knownDayCount is not null)
            payload["dayCount"] = knownDayCount;
        if (knownDayCount == "BusinessDays")
            payload["dayCountBase"] = AccrualConvention.BusinessDayBase;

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

    private static async IAsyncEnumerable<InstrumentClaimSet> Enumerate(
        IReadOnlyList<InstrumentClaimSet> sets,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var set in sets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return set;
        }

        await ValueTask.CompletedTask;
    }
}
