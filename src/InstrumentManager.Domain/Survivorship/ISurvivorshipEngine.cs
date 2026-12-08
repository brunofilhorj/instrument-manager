namespace InstrumentManager.Domain;

public interface ISurvivorshipEngine
{
    ResolutionResult Resolve(ResolveInput input);

    IReadOnlyList<ResolutionResult> ResolveGroup(IReadOnlyList<ResolveInput> group);
}
