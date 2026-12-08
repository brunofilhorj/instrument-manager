namespace InstrumentManager.Domain;

public sealed record Instrument(
    Guid InstrumentId,
    InstrumentKind Kind,
    string? Subtype,
    InstrumentStatus Status,
    string Name,
    string Currency,
    Guid? SecurityId,
    Guid? IssuerId,
    Guid? AssetId,
    Guid? UnderlyingRef,
    InstrumentExtension? Extension)
{
    public InstrumentKind Kind
    {
        get;
        init => field = Match(value, Extension);
    } = Match(Kind, Extension);

    public Guid InstrumentId
    {
        get;
        init => field = Guard.NotEmpty(value, nameof(InstrumentId));
    } = Guard.NotEmpty(InstrumentId, nameof(InstrumentId));

    public string Name
    {
        get;
        init => field = Guard.NotBlank(value, nameof(Name));
    } = Guard.NotBlank(Name, nameof(Name));

    public string Currency
    {
        get;
        init => field = Guard.NotBlank(value, nameof(Currency));
    } = Guard.NotBlank(Currency, nameof(Currency));

    public InstrumentExtension? Extension
    {
        get;
        init => field = Matches(Kind, value);
    } = Matches(Kind, Extension);

    private static InstrumentKind Match(InstrumentKind kind, InstrumentExtension? extension)
    {
        Matches(kind, extension);
        return kind;
    }

    private static InstrumentExtension? Matches(InstrumentKind kind, InstrumentExtension? extension)
    {
        if (extension is null || extension.BelongsTo(kind))
            return extension;

        throw new ArgumentException(
            $"A extensão {extension.GetType().Name} não corresponde ao kind {kind}.",
            nameof(Extension));
    }
}
