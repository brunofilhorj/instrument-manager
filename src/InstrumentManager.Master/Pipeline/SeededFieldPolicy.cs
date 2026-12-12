using InstrumentManager.Contracts;
using InstrumentManager.Domain;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Política de survivorship carregada da semente versionada em Contracts.
/// </summary>
public sealed class SeededFieldPolicy
{
    private readonly FieldPolicyDocument _document;

    public SeededFieldPolicy(FieldPolicyDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
    }

    public static SeededFieldPolicy Load() => new(FieldPolicySeed.Load());

    public FieldPolicy For(InstrumentKind kind, string path) =>
        _document.PolicyFor(kind.ToString(), path);

    public IReadOnlyList<string> WithGroup(InstrumentKind kind, string path)
    {
        var groupId = _document.GroupId(kind.ToString(), path);
        if (groupId is null)
            return [path];

        foreach (var assetClass in _document.Classes)
        {
            if (!assetClass.HasKind(kind.ToString()))
                continue;

            foreach (var group in assetClass.Groups)
            {
                if (string.Equals(group.Id, groupId, StringComparison.Ordinal))
                    return group.Paths;
            }
        }

        return [path];
    }
}
