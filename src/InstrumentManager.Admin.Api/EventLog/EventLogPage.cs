namespace InstrumentManager.Admin.Api.EventLog;

/// <summary>A page of the event log, newest first. <see cref="NextCursor"/> is null on the last page.</summary>
public sealed record EventLogPage(IReadOnlyList<EventLogEntry> Items, string? NextCursor);
