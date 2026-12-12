namespace InstrumentManager.Sources;

public interface IInstrumentMapper
{
    string Format { get; }

    IAsyncEnumerable<InstrumentClaimSet> MapAsync(RawEnvelope raw, CancellationToken cancellationToken);
}
