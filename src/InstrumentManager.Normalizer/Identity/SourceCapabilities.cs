namespace InstrumentManager.Normalizer.Identity;

public sealed record SourceCapabilities(string SourceSystem, bool CanCreateInstruments, bool CanAddAliases)
{
    public static SourceCapabilities Inoa { get; } = new("inoa", CanCreateInstruments: true, CanAddAliases: true);

    public string SourceSystem { get; } = string.IsNullOrWhiteSpace(SourceSystem)
        ? throw new ArgumentException("SourceSystem vazio.", nameof(SourceSystem))
        : SourceSystem.Trim();
}
