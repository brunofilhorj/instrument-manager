namespace InstrumentManager.Sources;

/// <summary>
/// Translates one payload format into claims. A pure function with no clock: the caller says what day it is,
/// so replaying an old batch gives the same result. Implementations need a parameterless constructor to be
/// found by <see cref="MapperRegistry.Discover"/>.
/// </summary>
public interface IInstrumentMapper
{
    string Format { get; }

    /// <summary>
    /// One result per item of the payload. An item with invalid data becomes a discard with its reason;
    /// only a payload that cannot be read at all throws.
    /// </summary>
    IEnumerable<MappingResult> Map(RawEnvelope raw, DateOnly today);
}
