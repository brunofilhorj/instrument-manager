namespace InstrumentManager.Domain;

public static class KindResolver
{
    private const string DebtCategory = "Debt";

    private static readonly Dictionary<string, DebtProduct> DebtProducts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CDB"] = new(InstrumentKind.CDB, FixedIncomeType.CDB, "BankCd"),
        ["LF"] = new(InstrumentKind.LF, FixedIncomeType.LF, "FinancialBill"),
        ["LCI"] = new(InstrumentKind.LCI, FixedIncomeType.LCI, null),
        ["LCA"] = new(InstrumentKind.LCA, FixedIncomeType.LCA, null),
        ["LCD"] = new(InstrumentKind.LCD, FixedIncomeType.LCD, null),
        // "RealState" is how the source spells it.
        ["CRI"] = new(InstrumentKind.CRI, FixedIncomeType.CRI, "RealStateReceivableCertificates"),
        ["CRA"] = new(InstrumentKind.CRA, FixedIncomeType.CRA, "AgribusinessReceivableCertificates"),
        ["DEB"] = new(InstrumentKind.Debenture, FixedIncomeType.Debenture, null),
        ["Lft"] = new(InstrumentKind.GovernmentBond, FixedIncomeType.LFT, "Bonds"),
        ["NtnB"] = new(InstrumentKind.GovernmentBond, FixedIncomeType.NTNB, "Bonds"),
    };

    private static readonly Dictionary<string, InstrumentKind> AssetCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Stocks"] = InstrumentKind.Equity,
        ["FixedIncomeEtf"] = InstrumentKind.ETF,
    };

    private static readonly Dictionary<string, InstrumentKind> Categories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Equity"] = InstrumentKind.Equity,
        ["Fund"] = InstrumentKind.Fund,
    };

    /// <summary>
    /// Combines the signals into one class. In <c>Debt</c> the class comes from <paramref name="debtType"/>, and
    /// <paramref name="debtCategory"/> only checks it: the category alone would turn any bond into a CDB.
    /// </summary>
    public static KindResolution Resolve(
        string? cfiCode,
        string? consolidatedAssetCode,
        string? instrumentCategory,
        string? debtType = null,
        string? debtCategory = null)
    {
        var asset = Lookup(AssetCodes, consolidatedAssetCode);
        var cfi = FromCfi(cfiCode);
        var category = Lookup(Categories, instrumentCategory);

        var votes = new List<InstrumentKind>();
        if (asset is not null)
            votes.Add(asset.Value);
        if (cfi is not null)
            votes.Add(cfi.Value);
        if (category is not null)
            votes.Add(category.Value);

        // A fund or ETF can arrive as Debt; its own signals win.
        DebtProduct? product = null;
        if (IsDebt(instrumentCategory) && !IsFundFamily(asset) && !IsFundFamily(cfi))
        {
            product = ProductOf(debtType);
            if (product is null)
                return KindResolution.Unsupported(UnsupportedReason(debtType));
            if (Contradicts(product, debtCategory))
                return KindResolution.Quarantine($"type {Normalize(debtType)} contradiz ipnCategory {Normalize(debtCategory)}.");
            votes.Add(product.Kind);
        }

        var distinct = votes.Distinct().ToArray();
        var kind = Narrow(distinct);
        if (kind is not null)
            return KindResolution.Of(kind.Value, product?.Type);

        var reason = distinct.Length == 0
            ? "Nenhum sinal suficiente para o kind."
            : "cfiCode, consolidatedAssetCode e instrumentCategory discordam.";
        return KindResolution.Unsupported(reason);
    }

    private static bool IsDebt(string? category) =>
        string.Equals(Normalize(category), DebtCategory, StringComparison.OrdinalIgnoreCase);

    private static DebtProduct? ProductOf(string? debtType) =>
        Normalize(debtType) is { } type ? DebtProducts.GetValueOrDefault(type) : null;

    // Only a category that belongs to another product contradicts; an unknown one says nothing.
    private static bool Contradicts(DebtProduct product, string? debtCategory)
    {
        var received = Normalize(debtCategory);
        return received is not null
            && !received.Equals(product.ExpectedCategory, StringComparison.OrdinalIgnoreCase)
            && DebtProducts.Values.Any(other => received.Equals(other.ExpectedCategory, StringComparison.OrdinalIgnoreCase));
    }

    private static string UnsupportedReason(string? debtType) =>
        Normalize(debtType) is { } type
            ? $"Debt com type sem suporte: {type}."
            : "Debt sem type (ausente ou Unset).";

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

    private sealed record DebtProduct(InstrumentKind Kind, FixedIncomeType Type, string? ExpectedCategory);
}

public enum KindOutcome
{
    Resolved,

    /// <summary>No class the system knows, or signals too weak to choose one: the item is refused.</summary>
    Unsupported,

    /// <summary>The source contradicts itself about the product: a person has to look at it.</summary>
    Contradiction,
}

public sealed record KindResolution
{
    private KindResolution(KindOutcome outcome, InstrumentKind? kind, FixedIncomeType? fixedIncomeType, string? reason)
    {
        Outcome = outcome;
        Kind = kind;
        FixedIncomeType = fixedIncomeType;
        Reason = reason;
    }

    public KindOutcome Outcome { get; }

    public InstrumentKind? Kind { get; }

    /// <summary>The product inside the class, when the source's type chose the class.</summary>
    public FixedIncomeType? FixedIncomeType { get; }

    public string? Reason { get; }

    public static KindResolution Of(InstrumentKind kind, FixedIncomeType? fixedIncomeType = null) =>
        new(KindOutcome.Resolved, kind, fixedIncomeType, null);

    public static KindResolution Unsupported(string reason) => new(KindOutcome.Unsupported, null, null, reason);

    public static KindResolution Quarantine(string reason) => new(KindOutcome.Contradiction, null, null, reason);
}
