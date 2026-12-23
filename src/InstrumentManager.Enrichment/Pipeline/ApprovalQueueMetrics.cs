using InstrumentManager.Telemetry;

namespace InstrumentManager.Enrichment.Pipeline;

public sealed class ApprovalQueueMetrics()
    : BacklogMetrics("InstrumentManager.Enrichment", "enrichment.approval", "Enrichment items waiting for approval.");
