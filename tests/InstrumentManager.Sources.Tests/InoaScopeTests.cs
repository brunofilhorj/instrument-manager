using InstrumentManager.Domain;
using InstrumentManager.Sources;
using InstrumentManager.Sources.Inoa;

namespace InstrumentManager.Sources.Tests;

public class InoaScopeTests
{
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 8, 18, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 8);

    private readonly InoaMapper _mapper = new();

    [Fact]
    public void Otc_fund_is_mapped_and_left_to_the_source_profile()
    {
        var envelope = Envelope("funds.json");

        var result = Assert.Single(_mapper.Map(envelope, Today));

        Assert.NotEqual(MappingDiscard.OutOfScope, result.Discard);
        Assert.NotNull(result.ClaimSet);
        Assert.Null(result.Reason);
        Assert.Equal(InstrumentKind.Fund, result.ClaimSet.Kind);
        Assert.NotEmpty(_mapper.Map(envelope, Today).ClaimSets());
    }

    [Theory]
    [InlineData("options.json")]
    [InlineData("futures.json")]
    public void Derivative_is_ignored_with_a_reason(string fileName)
    {
        var result = Assert.Single(_mapper.Map(Envelope(fileName), Today));

        Assert.NotEqual(MappingDiscard.OutOfScope, result.Discard);
        Assert.Null(result.ClaimSet);
        Assert.Equal("Sem mapeamento para derivativos.", result.Reason);
    }

    /// <summary>
    /// A forward carries the CFI of the stock it settles in. The market of an ETF or a bond can also read "TERMO", so
    /// only the category tells a forward.
    /// </summary>
    [Fact]
    public void Forward_is_refused_instead_of_becoming_the_stock()
    {
        var results = _mapper.Map(Envelope("2026-12-24/forwards.json"), Today).ToArray();

        Assert.Equal(4, results.Length);
        Assert.All(results, result =>
        {
            Assert.Null(result.ClaimSet);
            Assert.Equal(MappingDiscard.Unmapped, result.Discard);
            Assert.Equal("Sem mapeamento para derivativos.", result.Reason);
        });
    }

    [Fact]
    public void Stock_lines_of_the_same_sample_are_still_mapped()
    {
        var results = _mapper.Map(Envelope("2026-12-24/equities-petr4.json"), Today).ToArray();

        Assert.Equal(6, results.Length);
        Assert.All(results, result => Assert.Equal(InstrumentKind.Equity, result.ClaimSet?.Kind));
    }

    private static RawEnvelope Envelope(string fileName) => new(
        KnownSources.Inoa,
        "batch",
        InoaFormats.Json,
        File.ReadAllBytes(SamplePath(fileName)),
        ObservedAt,
        fileName,
        new Dictionary<string, string>());

    private static string SamplePath(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "samples", "inoa", fileName);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Amostra {fileName} não encontrada a partir de {AppContext.BaseDirectory}.");
    }
}
