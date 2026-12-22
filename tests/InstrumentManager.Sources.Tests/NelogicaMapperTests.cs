using System.Text.Json;
using System.Text.Json.Nodes;
using InstrumentManager.Domain;
using InstrumentManager.Sources;
using InstrumentManager.Sources.Nelogica;

namespace InstrumentManager.Sources.Tests;

public sealed class NelogicaMapperTests
{
    private static readonly DateTimeOffset ReceivedAt = new(2026, 12, 17, 18, 5, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 17);
    private readonly NelogicaMapper _mapper = new();

    [Fact]
    public void Enbr3f_maps_shadow_claim_fields_and_source_scoped_identifiers()
    {
        var set = Assert.Single(_mapper.Map(Envelope("enbr3f.json"), Today).ClaimSets());

        Assert.Equal(InstrumentKind.Equity, set.Kind);
        Assert.Equal(new DateTimeOffset(2026, 12, 17, 18, 0, 0, TimeSpan.Zero), set.ObservedAt);
        AssertIdentifier(set, IdentifierType.VENDOR_ID, "bf3a8b26-5035-4e51-8b6a-7284d28289fd");
        AssertIdentifier(set, IdentifierType.ISIN, "BRENBRACNOR2");
        AssertIdentifier(set, IdentifierType.TICKER, "ENBR3F");
        Assert.Equal("ENERGIAS BR ON NM - Nelogica", Text(set, "name"));
        Assert.Equal("BRL", Text(set, "currency"));
        Assert.Equal("Active", Text(set, "status"));
        Assert.Equal(1m, Number(set, "equity.lotSize"));
        Assert.Equal(0.01m, Number(set, "equity.tickSize"));
        Assert.DoesNotContain(set.Claims, claim => claim.Path is "issuer.cnpj" or "fund.cnpj" or "lastPrice");
    }

    [Theory]
    [InlineData("0001-01-01T00:00:00Z")]
    [InlineData("1753-01-01T00:00:00Z")]
    [InlineData("2999-12-31T00:00:00Z")]
    [InlineData("9999-12-31T00:00:00Z")]
    public void Zero_sizes_and_sentinel_updated_at_are_absent(string updatedAt)
    {
        var payload = JsonNode.Parse(File.ReadAllText(FixturePath("enbr3f.json")))!.AsObject();
        payload["lotSize"] = 0;
        payload["tickSize"] = 0;
        payload["updatedAt"] = updatedAt;
        payload["expirationDate"] = "9999-12-31T00:00:00Z";

        var set = Assert.Single(_mapper.Map(Envelope(JsonSerializer.SerializeToUtf8Bytes(payload)), Today).ClaimSets());

        Assert.Equal(ReceivedAt, set.ObservedAt);
        Assert.DoesNotContain(set.Claims, claim =>
            claim.Path is "equity.lotSize" or "equity.tickSize" or "derivative.expiry");
    }

    [Fact]
    public void Cnpj_claim_path_depends_on_instrument_type()
    {
        var stock = JsonNode.Parse(File.ReadAllText(FixturePath("enbr3f.json")))!.AsObject();
        stock["cnpj"] = "05000005000138";
        var stockSet = Assert.Single(_mapper.Map(Envelope(JsonSerializer.SerializeToUtf8Bytes(stock)), Today).ClaimSets());
        Assert.Equal("05000005000138", Text(stockSet, "issuer.cnpj"));
        Assert.DoesNotContain(stockSet.Claims, claim => claim.Path == "fund.cnpj");

        var fund = JsonNode.Parse(stock.ToJsonString())!.AsObject();
        fund["instrumentType"] = "fii";
        var fundSet = Assert.Single(_mapper.Map(Envelope(JsonSerializer.SerializeToUtf8Bytes(fund)), Today).ClaimSets());
        Assert.Equal("05000005000138", Text(fundSet, "fund.cnpj"));
        Assert.DoesNotContain(fundSet.Claims, claim => claim.Path == "issuer.cnpj");
        Assert.DoesNotContain(fundSet.Claims, claim => claim.Path.StartsWith("equity.", StringComparison.Ordinal));
    }

    [Fact]
    public void Derivatives_are_unresolved_and_unknown_types_are_quarantined()
    {
        var payload = JsonNode.Parse(File.ReadAllText(FixturePath("enbr3f.json")))!.AsObject();
        payload["instrumentType"] = "future";
        var derivative = Assert.Single(_mapper.Map(Envelope(JsonSerializer.SerializeToUtf8Bytes(payload)), Today));
        Assert.Null(derivative.ClaimSet);
        Assert.Equal(MappingDiscard.Unmapped, derivative.Discard);
        Assert.Equal("Sem mapeamento para derivativos.", derivative.Reason);

        payload["instrumentType"] = "bond";
        var unknown = Assert.Single(_mapper.Map(Envelope(JsonSerializer.SerializeToUtf8Bytes(payload)), Today));
        Assert.Null(unknown.ClaimSet);
        Assert.Equal(MappingDiscard.Quarantined, unknown.Discard);
        Assert.Contains("bond", unknown.Reason, StringComparison.Ordinal);
    }

    private static RawEnvelope Envelope(string fileName) => Envelope(File.ReadAllBytes(FixturePath(fileName)));

    private static RawEnvelope Envelope(byte[] payload) => new(
        KnownSources.Nelogica,
        "batch-nelogica",
        NelogicaFormats.Json,
        payload,
        ReceivedAt,
        "instrument.json",
        new Dictionary<string, string>());

    private static void AssertIdentifier(InstrumentClaimSet set, IdentifierType type, string value)
    {
        var identifier = Assert.Single(set.Identifiers, candidate => candidate.Type == type);
        Assert.Equal(value, identifier.Value);
        Assert.Null(identifier.Venue);
    }

    private static string? Text(InstrumentClaimSet set, string path) =>
        Claim(set, path).Value.GetString();

    private static decimal Number(InstrumentClaimSet set, string path) =>
        Claim(set, path).Value.GetDecimal();

    private static Claim Claim(InstrumentClaimSet set, string path) =>
        Assert.Single(set.Claims, claim => claim.Path == path);

    private static string FixturePath(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "tests", "fixtures", "nelogica", fileName);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Fixture {fileName} was not found from {AppContext.BaseDirectory}.");
    }
}
