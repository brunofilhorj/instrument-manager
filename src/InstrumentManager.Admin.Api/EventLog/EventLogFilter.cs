namespace InstrumentManager.Admin.Api.EventLog;

/// <summary>
/// Filters of <c>GET /events</c>. <see cref="Origin"/> is <c>registry</c> or a topic; <see cref="Type"/> matches the
/// event type or, ending with a dot, its prefix (<c>dq.</c>); <see cref="Text"/> searches subject, correlation and payload.
/// </summary>
public sealed record EventLogFilter(string? Origin, string? Type, string? Text, EventLogCursor? Before, int Limit)
{
    public const int DefaultLimit = 50;

    public const int MaxLimit = 200;

    public const string RegistryOrigin = "registry";
}
