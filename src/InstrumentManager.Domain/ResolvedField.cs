using System.Text.Json;

namespace InstrumentManager.Domain;

public sealed record ResolvedField(
    Guid InstrumentId,
    string Path,
    JsonElement Value,
    Guid WinningClaimId,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    DateTimeOffset RecordedAt)
{
    public Guid InstrumentId
    {
        get;
        init => field = Guard.NotEmpty(value, nameof(InstrumentId));
    } = Guard.NotEmpty(InstrumentId, nameof(InstrumentId));

    public string Path
    {
        get;
        init => field = Guard.NotBlank(value, nameof(Path));
    } = Guard.NotBlank(Path, nameof(Path));

    public JsonElement Value
    {
        get;
        init => field = value.ValueKind == JsonValueKind.Undefined
            ? throw new ArgumentException("Valor resolvido indefinido.", nameof(Value))
            : value;
    } = Value.ValueKind == JsonValueKind.Undefined
        ? throw new ArgumentException("Valor resolvido indefinido.", nameof(Value))
        : Value;

    public Guid WinningClaimId
    {
        get;
        init => field = Guard.NotEmpty(value, nameof(WinningClaimId));
    } = Guard.NotEmpty(WinningClaimId, nameof(WinningClaimId));

    public DateOnly ValidFrom
    {
        get;
        init
        {
            field = Guard.KnownDate(value, nameof(ValidFrom))!.Value;
            Guard.Period(field, ValidTo, nameof(ValidTo));
        }
    } = Guard.KnownDate(ValidFrom, nameof(ValidFrom))!.Value;

    public DateOnly? ValidTo
    {
        get;
        init => field = Close(ValidFrom, value);
    } = Close(ValidFrom, ValidTo);

    private static DateOnly? Close(DateOnly validFrom, DateOnly? validTo)
    {
        var to = Guard.KnownDate(validTo, nameof(ValidTo));
        Guard.Period(validFrom, to, nameof(ValidTo));
        return to;
    }
}
