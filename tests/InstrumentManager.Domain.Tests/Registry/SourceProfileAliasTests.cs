using System.Text.Json;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain.Tests.Registry;

public sealed class SourceProfileAliasTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_the_field_the_right_to_create_instruments_decides(bool canCreate)
    {
        var profile = new SourceProfile("fonte", canCreate, targets: []);

        Assert.All(Enum.GetValues<IdentifierType>(), type => Assert.Equal(canCreate, profile.CanAddAlias(type)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_filled_list_decides_alone(bool canCreate)
    {
        var profile = new SourceProfile("fonte", canCreate, targets: [], aliasTypes: [IdentifierType.INTERNAL_CODE]);

        Assert.True(profile.CanAddAlias(IdentifierType.INTERNAL_CODE));
        Assert.False(profile.CanAddAlias(IdentifierType.TICKER));
    }

    [Fact]
    public void An_empty_list_allows_none_even_for_a_source_that_creates()
    {
        var profile = new SourceProfile("fonte", canCreateInstruments: true, targets: [], aliasTypes: []);

        Assert.All(Enum.GetValues<IdentifierType>(), type => Assert.False(profile.CanAddAlias(type)));
    }

    [Theory]
    [InlineData("""{"sourceId":"fonte","canCreateInstruments":true,"targets":[]}""", null)]
    [InlineData("""{"sourceId":"fonte","canCreateInstruments":true,"targets":[],"aliasTypes":[]}""", 0)]
    [InlineData("""{"sourceId":"fonte","canCreateInstruments":true,"targets":[],"aliasTypes":["TICKER"]}""", 1)]
    public void Json_keeps_absent_and_empty_apart(string json, int? count)
    {
        var profile = JsonSerializer.Deserialize<SourceProfile>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.Equal(count, profile.AliasTypes?.Count);
    }

    [Fact]
    public void Unknown_identifier_type_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SourceProfile("fonte", canCreateInstruments: false, targets: [], aliasTypes: [(IdentifierType)999]));
}
