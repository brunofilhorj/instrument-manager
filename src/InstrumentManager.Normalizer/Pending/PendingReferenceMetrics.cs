using InstrumentManager.Telemetry;

namespace InstrumentManager.Normalizer.Pending;

public sealed class PendingReferenceMetrics()
    : BacklogMetrics("InstrumentManager.Normalizer", "normalizer.references", "Items waiting for an instrument they cite.");
