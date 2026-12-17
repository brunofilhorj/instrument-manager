using System.Text.Json;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Domain;

public sealed record ClaimRecord(
    Guid ClaimId,
    Guid InstrumentId,
    string Path,
    JsonElement Value,
    string SourceId,
    DateTimeOffset ObservedAt,
    DateTimeOffset RecordedAt,
    double Confidence,
    DateOnly? ValidFrom = null,
    DateOnly? ValidTo = null,
    bool Revoked = false,
    string? UpstreamOrigin = null,
    SourceMode Mode = SourceMode.Active)
{
    public Guid ClaimId
    {
        get;
        init => field = Guard.NotEmpty(value, nameof(ClaimId));
    } = Guard.NotEmpty(ClaimId, nameof(ClaimId));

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
            ? throw new ArgumentException("Valor do claim indefinido.", nameof(Value))
            : value;
    } = Value.ValueKind == JsonValueKind.Undefined
        ? throw new ArgumentException("Valor do claim indefinido.", nameof(Value))
        : Value;

    public string SourceId
    {
        get;
        init => field = Guard.NotBlank(value, nameof(SourceId));
    } = Guard.NotBlank(SourceId, nameof(SourceId));

    public DateOnly? ValidTo
    {
        get;
        init => field = Close(ValidFrom, value);
    } = Close(ValidFrom, ValidTo);

    public string? UpstreamOrigin
    {
        get;
        init => field = BlankToNull(value);
    } = BlankToNull(UpstreamOrigin);

    private static DateOnly? Close(DateOnly? validFrom, DateOnly? validTo)
    {
        Guard.Period(validFrom, validTo, nameof(ValidTo));
        return validTo;
    }

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
