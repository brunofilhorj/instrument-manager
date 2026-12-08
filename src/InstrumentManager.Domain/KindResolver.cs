namespace InstrumentManager.Domain;

public static class KindResolver
{
    private static readonly Dictionary<string, InstrumentKind> AssetCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Stocks"] = InstrumentKind.Equity,
        ["FixedIncomeEtf"] = InstrumentKind.ETF,
    };

    private static readonly Dictionary<string, InstrumentKind> Categories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Equity"] = InstrumentKind.Equity,
        ["Debt"] = InstrumentKind.CDB,
        ["Fund"] = InstrumentKind.Fund,
    };

    public static KindResolution Resolve(string? cfiCode, string? consolidatedAssetCode, string? instrumentCategory)
    {
        var asset = Lookup(AssetCodes, consolidatedAssetCode);
        var cfi = FromCfi(cfiCode);
        var category = Lookup(Categories, instrumentCategory);

        var votes = new List<InstrumentKind>();
        if (asset is not null)
            votes.Add(asset.Value);
        if (cfi is not null)
            votes.Add(cfi.Value);
        if (category is not null && !DebtCategoryLoses(category.Value, asset, cfi))
            votes.Add(category.Value);

        var distinct = votes.Distinct().ToArray();
        var kind = Narrow(distinct);
        if (kind is not null)
            return KindResolution.Of(kind.Value);

        var reason = distinct.Length == 0
            ? "Nenhum sinal suficiente para o kind."
            : "cfiCode, consolidatedAssetCode e instrumentCategory discordam.";
        return KindResolution.Quarantine(reason);
    }

    private static bool DebtCategoryLoses(InstrumentKind category, InstrumentKind? asset, InstrumentKind? cfi) =>
        category == InstrumentKind.CDB && (IsFundFamily(asset) || IsFundFamily(cfi));

    private static bool IsFundFamily(InstrumentKind? kind) =>
        kind is InstrumentKind.Fund or InstrumentKind.FII or InstrumentKind.ETF;

    private static InstrumentKind? Narrow(InstrumentKind[] kinds)
    {
        if (kinds.Length == 1)
            return kinds[0];

        var specific = new List<InstrumentKind>();
        var broadFund = false;
        foreach (var kind in kinds)
        {
            if (kind == InstrumentKind.Fund)
                broadFund = true;
            else
                specific.Add(kind);
        }

        if (broadFund && specific.Count == 1 && specific[0] is InstrumentKind.ETF or InstrumentKind.FII)
            return specific[0];

        return null;
    }

    private static InstrumentKind? FromCfi(string? cfiCode)
    {
        var code = Normalize(cfiCode);
        if (code is null)
            return null;

        return char.ToUpperInvariant(code[0]) switch
        {
            'E' => InstrumentKind.Equity,
            'C' => InstrumentKind.Fund,
            _ => null,
        };
    }

    private static InstrumentKind? Lookup(Dictionary<string, InstrumentKind> table, string? value)
    {
        var key = Normalize(value);
        if (key is null)
            return null;
        return table.TryGetValue(key, out var kind) ? kind : null;
    }

    private static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var trimmed = value.Trim();
        return trimmed.Equals("Unset", StringComparison.OrdinalIgnoreCase) ? null : trimmed;
    }
}

public sealed record KindResolution(InstrumentKind? Kind, string? Conflict)
{
    public bool IsQuarantine => Conflict is not null;

    public static KindResolution Of(InstrumentKind kind) => new(kind, null);

    public static KindResolution Quarantine(string reason) => new(null, reason);
}
