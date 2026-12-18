using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Sources.Tests;

public sealed class NelogicaDefaultProfileTests
{
    [Theory]
    [InlineData("Local", SourceMode.Shadow)]
    [InlineData("Development", SourceMode.Shadow)]
    [InlineData("Dev", SourceMode.Shadow)]
    [InlineData("Staging", SourceMode.Off)]
    [InlineData("Production", SourceMode.Off)]
    public void Phase_classes_use_the_environment_default(string environmentName, SourceMode expectedMode)
    {
        var profile = RegistryDefaults.NelogicaProfileForEnvironment(environmentName);

        Assert.Equal(KnownSources.Nelogica, profile.SourceId);
        Assert.False(profile.CanCreateInstruments);
        Assert.All(RegistryDefaults.PhaseKinds, kind =>
            Assert.Equal(expectedMode, ScopeDecider.Decide(profile, kind, "name")));
    }
}
