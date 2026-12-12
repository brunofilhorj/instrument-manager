namespace InstrumentManager.Sources;

[Flags]
public enum SourceCapabilities
{
    None = 0,
    Push = 1 << 0,
    Pull = 1 << 1,
    Snapshot = 1 << 2,
    Delta = 1 << 3,
    Backfill = 1 << 4,
}
