using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;
using InstrumentManager.Sources.Inoa;

namespace InstrumentManager.Sources.Tests;

/// <summary>
/// O perfil padrão do Inoa precisa decidir igual à guarda fixa da Fase 0 (<c>InScope</c>),
/// para que a troca da guarda pelo Registry não mude o que entra no cadastro.
/// </summary>
public class InoaDefaultProfileTests
{
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 8, 18, 0, 0, TimeSpan.Zero);

    private readonly InoaMapper _mapper = new(new FixedTime(ObservedAt));

    [Theory]
    [InlineData("equities.json")]
    [InlineData("cdb-cdbr260086u.json")]
    [InlineData("debts-etf-idkaetf11.json")]
    public void Every_claim_the_phase_zero_guard_maps_is_active(string fileName)
    {
        var claimSets = _mapper.Map(Envelope(fileName));

        Assert.NotEmpty(claimSets);
        Assert.All(claimSets, set => Assert.All(set.Claims, claim =>
            Assert.Equal(SourceMode.Active, ScopeDecider.Decide(RegistryDefaults.InoaProfile, set.Kind, claim.Path))));
    }

    [Fact]
    public void Fund_the_phase_zero_guard_ignores_is_off()
    {
        var result = Assert.Single(_mapper.MapResults(Envelope("funds.json")));

        Assert.True(result.OutOfScope);
        Assert.Equal(SourceMode.Off, ScopeDecider.Decide(RegistryDefaults.InoaProfile, InstrumentKind.Fund, "name"));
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
