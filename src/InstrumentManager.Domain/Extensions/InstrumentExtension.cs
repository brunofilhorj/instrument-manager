using System.Text.Json.Serialization;

namespace InstrumentManager.Domain;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "extension")]
[JsonDerivedType(typeof(EquityExtension), "equity")]
[JsonDerivedType(typeof(FixedIncomeExtension), "fixedIncome")]
[JsonDerivedType(typeof(FundExtension), "fund")]
public abstract record InstrumentExtension(int SchemaVersion)
{
    public int SchemaVersion { get; init; } = SchemaVersion == ExtensionJson.SchemaVersion
        ? SchemaVersion
        : throw new ArgumentOutOfRangeException(
            nameof(SchemaVersion),
            SchemaVersion,
            $"Versão de extensão suportada: {ExtensionJson.SchemaVersion}.");

    public abstract bool BelongsTo(InstrumentKind kind);
}
