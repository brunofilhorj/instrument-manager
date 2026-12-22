namespace InstrumentManager.Admin.Api.EventLog;

/// <summary>Section <c>Admin:EventLog</c>.</summary>
public sealed class EventLogOptions
{
    public const string Section = "Admin:EventLog";

    public const string ConsumerGroup = "admin.event-log";

    /// <summary>Rows older than this are deleted by <see cref="EventLogRetentionWorker"/>.</summary>
    public int RetentionDays { get; set; } = 30;
}
