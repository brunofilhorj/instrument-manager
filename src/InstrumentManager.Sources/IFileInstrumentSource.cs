namespace InstrumentManager.Sources;

/// <summary>File-backed source that polls one configured directory.</summary>
public interface IFileInstrumentSource : IInstrumentSource
{
    string DirectoryPath { get; }
}
