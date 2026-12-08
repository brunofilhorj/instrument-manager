using InstrumentManager.Contracts;

namespace InstrumentManager.Domain;

public sealed record ResolveInput(
    Guid InstrumentId,
    string Path,
    IReadOnlyList<ClaimRecord> Claims,
    ResolvedField? Current,
    FieldPolicy Policy,
    DateTimeOffset AsOf,
    bool Rejected = false,
    DateOnly? IssuedOn = null);
