namespace InstrumentManager.Sources;

public enum PriceType
{
    Open,
    High,
    Low,
    Last,
    Close,
    Theoretical,
    PU,
    Quota,
}

public sealed record PriceObservation(PriceType Type, decimal Value, string Currency, DateTimeOffset AsOf)
{
    public string Currency { get; } = string.IsNullOrWhiteSpace(Currency)
        ? throw new ArgumentException("Moeda vazia.", nameof(Currency))
        : Currency.Trim();
}
