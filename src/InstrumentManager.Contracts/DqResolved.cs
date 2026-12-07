namespace InstrumentManager.Contracts;

public sealed record DqResolved(
    string InstrumentId,
    string Path,
    string Decision,
    string WinningClaimId,
    string DecidedBy);
