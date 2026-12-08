using InstrumentManager.Domain;

namespace InstrumentManager.Domain.Tests;

public class InstrumentAliasTests
{
    private static readonly Guid AliasId = Guid.Parse("019b0000-0000-7000-8000-000000000010");
    private static readonly Guid InstrumentId = Guid.Parse("019b0000-0000-7000-8000-000000000001");

    [Fact]
    public void Alias_is_equal_by_value()
    {
        var left = Alias();
        var right = Alias();

        Assert.Equal(left, right);
        Assert.NotEqual(left, right with { IdValue = "ENBR3F" });
    }

    [Theory]
    [InlineData(IdentifierType.B3_SECURITY_ID, IdentifierScope.Global)]
    [InlineData(IdentifierType.CETIP_CODE, IdentifierScope.Global)]
    [InlineData(IdentifierType.SELIC_CODE, IdentifierScope.Global)]
    [InlineData(IdentifierType.CVM_CNPJ_SUBCLASS, IdentifierScope.Global)]
    [InlineData(IdentifierType.ANBIMA_CODE, IdentifierScope.Global)]
    [InlineData(IdentifierType.TICKER, IdentifierScope.Global)]
    [InlineData(IdentifierType.SYNTHETIC_HASH, IdentifierScope.Global)]
    [InlineData(IdentifierType.ISIN, IdentifierScope.Paper)]
    [InlineData(IdentifierType.VENDOR_ID, IdentifierScope.Source)]
    [InlineData(IdentifierType.INTERNAL_CODE, IdentifierScope.Source)]
    [InlineData(IdentifierType.BBG_TICKER, IdentifierScope.Source)]
    public void Each_identifier_type_has_one_uniqueness_scope(IdentifierType type, IdentifierScope scope)
    {
        Assert.Equal(scope, IdentifierTypes.Scope(type));
    }

    [Fact]
    public void Scopes_partition_every_identifier_type()
    {
        var classified = Enum.GetValues<IdentifierScope>()
            .SelectMany(IdentifierTypes.WithScope)
            .ToArray();

        Assert.Equal(Enum.GetValues<IdentifierType>().OrderBy(type => type), classified.OrderBy(type => type));
        Assert.Equal(classified.Length, classified.Distinct().Count());
        Assert.DoesNotContain(IdentifierType.ISIN, IdentifierTypes.WithScope(IdentifierScope.Global));
    }

    [Fact]
    public void Alias_rejects_blank_value_and_sentinel_dates()
    {
        var blank = Assert.Throws<ArgumentException>(() => Alias() with { IdValue = "  " });
        Assert.Equal("IdValue", blank.ParamName);

        var sentinel = Assert.Throws<ArgumentException>(() => Alias() with { ValidTo = new DateOnly(9999, 12, 31) });
        Assert.Equal("ValidTo", sentinel.ParamName);

        var inverted = Assert.Throws<ArgumentException>(() =>
            Alias() with { ValidFrom = new DateOnly(2026, 10, 28), ValidTo = new DateOnly(2026, 1, 1) });
        Assert.Equal("ValidTo", inverted.ParamName);
    }

    private static InstrumentAlias Alias() => new(
        AliasId,
        InstrumentId,
        IdentifierType.B3_SECURITY_ID,
        "ENBR3",
        "inoa",
        new DateOnly(2020, 1, 2),
        null);
}
