using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using InstrumentManager.Domain;
using InstrumentManager.Sources.Inoa;

namespace InstrumentManager.Sources.Nelogica;

public sealed class NelogicaMapper : IInstrumentMapper
{
    public string Format => NelogicaFormats.Json;

    public IAsyncEnumerable<InstrumentClaimSet> MapAsync(RawEnvelope raw, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(raw);
        cancellationToken.ThrowIfCancellationRequested();
        return Enumerate(Map(raw), cancellationToken);
    }

    public IReadOnlyList<InstrumentClaimSet> Map(RawEnvelope raw) =>
        ClaimSets(MapResults(raw));

    public IReadOnlyList<NelogicaMapResult> MapResults(RawEnvelope raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        if (!string.Equals(raw.Format, Format, StringComparison.Ordinal))
            throw new ArgumentException($"Format {raw.Format} is not {Format}.", nameof(raw));

        using var document = JsonDocument.Parse(raw.Payload);
        return MapResults(document.RootElement, raw.ReceivedAt);
    }

    public static IReadOnlyList<InstrumentClaimSet> Map(JsonElement payload, DateTimeOffset receivedAt) =>
        ClaimSets(MapResults(payload, receivedAt));

    public static IReadOnlyList<NelogicaMapResult> MapResults(JsonElement payload, DateTimeOffset receivedAt)
    {
        var results = new List<NelogicaMapResult>();
        if (payload.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in payload.EnumerateArray())
                results.Add(TryMapOne(item, receivedAt));
        }
        else
        {
            results.Add(TryMapOne(payload, receivedAt));
        }

        return results;
    }

    // The mapping is pure, so any exception comes from the item's data: it rejects the item, not the payload.
    private static NelogicaMapResult TryMapOne(JsonElement item, DateTimeOffset receivedAt)
    {
        try
        {
            return MapOne(item, receivedAt);
        }
        catch (Exception exception)
        {
            return NelogicaMapResult.Unresolved($"Failed to map the item: {exception.Message}");
        }
    }

    private static NelogicaMapResult MapOne(JsonElement item, DateTimeOffset receivedAt)
    {
        if (item.ValueKind != JsonValueKind.Object)
            return NelogicaMapResult.Quarantine("Instrument payload must be a JSON object.");

        var typeName = Text(item, "instrumentType");
        var kind = ResolveKind(typeName);
        if (kind is null)
        {
            if (IsDerivative(typeName))
                return NelogicaMapResult.Unresolved("Sem mapeamento para derivativos.");

            return NelogicaMapResult.Quarantine($"Unsupported Nelogica instrumentType '{typeName ?? "(missing)"}'.");
        }

        var symbol = Text(item, "symbol")?.ToUpperInvariant();
        var currency = Currency(item);
        var name = Text(item, "description");
        if (name is null || currency is null || symbol is null)
            return NelogicaMapResult.Quarantine("Nelogica instrument is missing a required name, currency, or ticker.");

        var identifiers = Identifiers(item, symbol);
        if (identifiers.Count == 0)
            return NelogicaMapResult.Quarantine("Nelogica instrument has no supported identity identifiers.");

        var observedAt = UpdatedAt(item) ?? receivedAt;
        var claims = new List<Claim>
        {
            TextClaim("name", name),
            TextClaim("currency", currency),
        };
        AddText(claims, "status", Status(item));
        AddIdentifierClaims(claims, identifiers);
        if (kind is InstrumentKind.Equity or InstrumentKind.Unit or InstrumentKind.BDR)
        {
            AddPositiveNumber(claims, "equity.lotSize", Number(item, "lotSize"));
            AddPositiveNumber(claims, "equity.tickSize", Number(item, "tickSize"));
        }

        var cnpj = Cnpj(item);
        AddText(claims, kind is InstrumentKind.FII or InstrumentKind.ETF ? "fund.cnpj" : "issuer.cnpj", cnpj);

        return NelogicaMapResult.Mapped(new InstrumentClaimSet(kind.Value, identifiers, claims, observedAt));
    }

    private static List<IdentifierRef> Identifiers(JsonElement item, string symbol)
    {
        var identifiers = new List<IdentifierRef>();
        if (Guid.TryParse(Text(item, "id"), out var vendorId))
            identifiers.Add(new IdentifierRef(IdentifierType.VENDOR_ID, vendorId.ToString("D")));

        var isin = InoaNormalizer.Isin(Text(item, "isin"));
        if (isin is not null)
            identifiers.Add(new IdentifierRef(IdentifierType.ISIN, isin));

        identifiers.Add(new IdentifierRef(IdentifierType.TICKER, symbol));
        return identifiers;
    }

    private static InstrumentKind? ResolveKind(string? instrumentType) => instrumentType?.ToLowerInvariant() switch
    {
        "stock" => InstrumentKind.Equity,
        "unit" => InstrumentKind.Unit,
        "bdr" => InstrumentKind.BDR,
        "fii" => InstrumentKind.FII,
        "etf" => InstrumentKind.ETF,
        _ => null,
    };

    private static bool IsDerivative(string? instrumentType) =>
        instrumentType?.ToLowerInvariant() is "option" or "warrant" or "future";

    private static string? Currency(JsonElement item)
    {
        var currency = Text(item, "currency");
        return currency is { Length: 3 } && currency.All(char.IsAsciiLetter)
            ? currency.ToUpperInvariant()
            : null;
    }

    private static string? Status(JsonElement item) => Text(item, "status")?.ToLowerInvariant() switch
    {
        "active" => nameof(InstrumentStatus.Active),
        "suspended" => nameof(InstrumentStatus.Suspended),
        "delisted" => nameof(InstrumentStatus.Delisted),
        _ => null,
    };

    private static string? Cnpj(JsonElement item) =>
        item.TryGetProperty("cnpj", out var value) ? InoaNormalizer.Cnpj(value) : null;

    private static DateTimeOffset? UpdatedAt(JsonElement item)
    {
        var value = Text(item, "updatedAt");
        if (!DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var updatedAt))
            return null;

        var date = DateOnly.FromDateTime(updatedAt.UtcDateTime);
        return date is { Year: 1 } or { Year: 1753 } or { Year: 2999 } or { Year: 9999 }
            ? null
            : updatedAt;
    }

    private static decimal? Number(JsonElement item, string propertyName) =>
        item.TryGetProperty(propertyName, out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetDecimal(out var number)
            ? number
            : null;

    private static string? Text(JsonElement item, string propertyName) =>
        item.TryGetProperty(propertyName, out var value) ? InoaNormalizer.Text(value) : null;

    private static void AddIdentifierClaims(List<Claim> claims, IReadOnlyList<IdentifierRef> identifiers)
    {
        foreach (var identifier in identifiers)
        {
            if (identifier.Type is IdentifierType.ISIN or IdentifierType.TICKER)
                AddText(claims, $"identifiers.{identifier.Type}", identifier.Value);
        }
    }

    private static void AddPositiveNumber(List<Claim> claims, string path, decimal? value)
    {
        if (value is > 0)
            claims.Add(new Claim(path, JsonSerializer.SerializeToElement(value.Value), null, null));
    }

    private static void AddText(List<Claim> claims, string path, string? value)
    {
        if (value is not null)
            claims.Add(TextClaim(path, value));
    }

    private static Claim TextClaim(string path, string value) =>
        new(path, JsonSerializer.SerializeToElement(value), null, null);

    private static IReadOnlyList<InstrumentClaimSet> ClaimSets(IReadOnlyList<NelogicaMapResult> results) =>
        results.Where(result => result.ClaimSet is not null)
            .Select(result => result.ClaimSet!)
            .ToArray();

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
