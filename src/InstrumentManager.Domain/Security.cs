namespace InstrumentManager.Domain;

public sealed record Security(
    Guid SecurityId,
    string? Isin,
    string? ShareClass,
    Guid IssuerId)
{
    public Guid SecurityId
    {
        get;
        init => field = Guard.NotEmpty(value, nameof(SecurityId));
    } = Guard.NotEmpty(SecurityId, nameof(SecurityId));

    public Guid IssuerId
    {
        get;
        init => field = Guard.NotEmpty(value, nameof(IssuerId));
    } = Guard.NotEmpty(IssuerId, nameof(IssuerId));
}
