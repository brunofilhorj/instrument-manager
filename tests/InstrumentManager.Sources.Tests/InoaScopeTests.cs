using InstrumentManager.Sources;
using InstrumentManager.Sources.Inoa;

namespace InstrumentManager.Sources.Tests;

public class InoaScopeTests
{
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 8, 18, 0, 0, TimeSpan.Zero);

    private readonly InoaMapper _mapper = new(new FixedTime(ObservedAt));

    [Fact]
    public void Otc_fund_is_ignored_with_a_reason_and_creates_no_instrument()
    {
        var envelope = Envelope("funds.json");

        var result = Assert.Single(_mapper.MapResults(envelope));

        Assert.True(result.OutOfScope);
        Assert.Null(result.ClaimSet);
        Assert.Equal("Kind Fund fora do escopo da fase.", result.Reason);
        Assert.Empty(_mapper.Map(envelope));
    }

    [Theory]
    [InlineData("options.json")]
    [InlineData("futures.json")]
    public void Derivative_is_ignored_with_a_reason(string fileName)
    {
        var result = Assert.Single(_mapper.MapResults(Envelope(fileName)));

        Assert.True(result.OutOfScope);
        Assert.Null(result.ClaimSet);
        Assert.Equal("Derivativo fora do escopo da fase.", result.Reason);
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
