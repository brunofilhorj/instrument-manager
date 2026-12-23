using System.Text;
using InstrumentManager.Sources.Inoa;
using InstrumentManager.Sources.Nelogica;

namespace InstrumentManager.Sources.Tests;

public sealed class MapperRegistryTests
{
    [Fact]
    public void Discover_finds_every_mapper_of_the_assembly()
    {
        var registry = MapperRegistry.Discover();

        Assert.Equal([EnrichmentFormats.Json, InoaFormats.Json, NelogicaFormats.Json], registry.Formats.Order(StringComparer.Ordinal));
        Assert.IsType<InoaMapper>(registry.Require(InoaFormats.Json));
        Assert.IsType<NelogicaMapper>(registry.Require(NelogicaFormats.Json));
    }

    [Fact]
    public void Repeated_format_fails_when_the_registry_is_built()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            new MapperRegistry([new InoaMapper(), new NelogicaMapper(), new InoaMapper()]));

        Assert.Contains(InoaFormats.Json, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_format_is_not_found_and_fails_when_required()
    {
        var registry = MapperRegistry.Discover();

        Assert.Null(registry.Find("unknown.format"));
        var error = Assert.Throws<InvalidOperationException>(() => registry.Require("unknown.format"));
        Assert.Equal("Format unknown.format has no mapper.", error.Message);
    }

    [Fact]
    public void Cadastral_fingerprint_is_an_optional_capability_that_ignores_daily_fields()
    {
        var registry = MapperRegistry.Discover();
        var fingerprint = Assert.IsAssignableFrom<ICadastralFingerprint>(registry.Require(InoaFormats.Json));

        var hash = fingerprint.CadastralHash(Json("""{ "symbol": "ENBR3", "lastPrice": 1 }"""));
        Assert.NotNull(hash);
        Assert.Equal(hash, fingerprint.CadastralHash(Json("""{ "symbol": "ENBR3", "lastPrice": 2 }""")));
        Assert.NotEqual(hash, fingerprint.CadastralHash(Json("""{ "symbol": "ENBR3F", "lastPrice": 1 }""")));
        Assert.Null(fingerprint.CadastralHash(Json("not json")));
        Assert.Null(fingerprint.CadastralHash(Json("""{ "symbol": "\ud800" }""")));
        Assert.IsNotAssignableFrom<ICadastralFingerprint>(registry.Require(NelogicaFormats.Json));
    }

    private static byte[] Json(string text) => Encoding.UTF8.GetBytes(text);
}
