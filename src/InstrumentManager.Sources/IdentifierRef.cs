using InstrumentManager.Domain;

namespace InstrumentManager.Sources;

public sealed record IdentifierRef(IdentifierType Type, string Value, string? Venue = null)
{
    public string Value { get; } = string.IsNullOrWhiteSpace(Value)
        ? throw new ArgumentException("Valor do identificador vazio.", nameof(Value))
        : Value.Trim();

    public string? Venue { get; } = string.IsNullOrWhiteSpace(Venue) ? null : Venue.Trim();
}
