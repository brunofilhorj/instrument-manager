using InstrumentManager.Domain;
using InstrumentManager.Sources;
using InstrumentManager.Sources.Inoa;

namespace InstrumentManager.Sources.Tests;

public class InoaScopeTests
{
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 8, 18, 0, 0, TimeSpan.Zero);

    private readonly InoaMapper _mapper = new(new FixedTime(ObservedAt));

    [Fact]
    public void Otc_fund_is_mapped_and_left_to_the_source_profile()
    {
        var envelope = Envelope("funds.json");

        var result = Assert.Single(_mapper.MapResults(envelope));

        Assert.False(result.OutOfScope);
        Assert.NotNull(result.ClaimSet);
        Assert.Null(result.Reason);
        Assert.Equal(InstrumentKind.Fund, result.ClaimSet.Kind);
        Assert.NotEmpty(_mapper.Map(envelope));
    }

    [Theory]
    [InlineData("options.json")]
    [InlineData("futures.json")]
    public void Derivative_is_ignored_with_a_reason(string fileName)
    {
        var result = Assert.Single(_mapper.MapResults(Envelope(fileName)));

        Assert.False(result.OutOfScope);
        Assert.Null(result.ClaimSet);
        Assert.Equal("Sem mapeamento para derivativos.", result.Reason);
    }

    private static RawEnvelope Envelope(string fileName) => new(
        InoaFileSource.DefaultSourceId,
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

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
