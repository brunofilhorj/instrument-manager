namespace InstrumentManager.Domain;

public sealed record NormalizedIdentifier(
    IdentifierType Type,
    string Value,
    string? SourceSystem,
    string? Venue,
    DateOnly? ValidFrom,
    DateOnly? ValidTo)
{
    public string Value
    {
        get;
        init => field = Guard.NotBlank(value, nameof(Value));
    } = Guard.NotBlank(Value, nameof(Value));

    public DateOnly? ValidFrom
    {
        get;
        init
        {
            field = Guard.KnownDate(value, nameof(ValidFrom));
            Guard.Period(field, ValidTo, nameof(ValidTo));
        }
    } = Guard.KnownDate(ValidFrom, nameof(ValidFrom));

    public DateOnly? ValidTo
    {
        get;
        init => field = Close(ValidFrom, value);
    } = Close(ValidFrom, ValidTo);

    private static DateOnly? Close(DateOnly? validFrom, DateOnly? validTo)
    {
        var to = Guard.KnownDate(validTo, nameof(ValidTo));
        Guard.Period(validFrom, to, nameof(ValidTo));
        return to;
    }
}
