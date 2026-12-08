namespace InstrumentManager.Domain;

public sealed record InstrumentAlias(
    Guid AliasId,
    Guid InstrumentId,
    IdentifierType IdType,
    string IdValue,
    string SourceSystem,
    DateOnly? ValidFrom,
    DateOnly? ValidTo)
{
    public Guid AliasId
    {
        get;
        init => field = Guard.NotEmpty(value, nameof(AliasId));
    } = Guard.NotEmpty(AliasId, nameof(AliasId));

    public Guid InstrumentId
    {
        get;
        init => field = Guard.NotEmpty(value, nameof(InstrumentId));
    } = Guard.NotEmpty(InstrumentId, nameof(InstrumentId));

    public string IdValue
    {
        get;
        init => field = Guard.NotBlank(value, nameof(IdValue));
    } = Guard.NotBlank(IdValue, nameof(IdValue));

    public string SourceSystem
    {
        get;
        init => field = Guard.NotBlank(value, nameof(SourceSystem));
    } = Guard.NotBlank(SourceSystem, nameof(SourceSystem));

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
