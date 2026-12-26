namespace InstrumentManager.Domain;

public sealed record AliasCandidate(
    Guid InstrumentId,
    IdentifierType Type,
    string Value,
    string? Venue,
    string? Segment,
    DateOnly? ValidFrom,
    DateOnly? ValidTo,
    string? SourceSystem = null,
    string? Market = null)
{
    public Guid InstrumentId
    {
        get;
        init => field = Guard.NotEmpty(value, nameof(InstrumentId));
    } = Guard.NotEmpty(InstrumentId, nameof(InstrumentId));

    public string Value
    {
        get;
        init => field = Guard.NotBlank(value, nameof(Value));
    } = Guard.NotBlank(Value, nameof(Value));

    public string? Venue
    {
        get;
        init => field = BlankToNull(value);
    } = BlankToNull(Venue);

    public string? Segment
    {
        get;
        init => field = BlankToNull(value);
    } = BlankToNull(Segment);

    public string? SourceSystem
    {
        get;
        init => field = BlankToNull(value);
    } = BlankToNull(SourceSystem);

    public string? Market
    {
        get;
        init => field = BlankToNull(value);
    } = BlankToNull(Market);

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

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
