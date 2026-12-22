using InstrumentManager.Contracts;
using InstrumentManager.Messaging;

namespace InstrumentManager.Admin.Api.EventLog;

/// <summary>
/// Consumes the topics that feed the event log (<c>im.admin.v1</c>, <c>im.dq.v1</c>, <c>im.instrument.events.v1</c>
/// and <c>im.ingest.v1</c>) and records every envelope. Delivery is at least once: the store ignores an
/// <c>EventId</c> it already has.
/// </summary>
public sealed class EventLogHandler(EventLogStore store) : IEventHandler<object>
{
    public Task HandleAsync(EventEnvelope<object> envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return store.RecordAsync(envelope, cancellationToken);
    }
}
