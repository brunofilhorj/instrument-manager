using InstrumentManager.Contracts;

namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Política de survivorship por campo, versionada no Registry no mesmo formato da semente
/// (<c>field-policy.v1.json</c>). A validação é a mesma da semente.
/// </summary>
public sealed record FieldPolicySet
{
    public FieldPolicySet(FieldPolicyDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        FieldPolicySeed.Validate(document);
        Document = document;
    }

    public FieldPolicyDocument Document { get; }

    /// <summary>Política do caminho na classe, com os padrões da classe quando não há override.</summary>
    public FieldPolicy PolicyFor(InstrumentKind kind, string path) =>
        Document.PolicyFor(kind.ToString(), path);

    /// <summary>A política tem classe para o kind (sem ela, <see cref="PolicyFor"/> recusa o kind).</summary>
    public bool Covers(InstrumentKind kind) =>
        Document.Classes.Any(assetClass => assetClass.HasKind(kind.ToString()));

    /// <summary>
    /// Caminhos com override ou grupo na classe do kind. Os demais caminhos seguem os padrões do documento.
    /// </summary>
    public IReadOnlyList<string> ConfiguredPaths(InstrumentKind kind) =>
        Document.Classes
            .Where(assetClass => assetClass.HasKind(kind.ToString()))
            .SelectMany(assetClass => assetClass.Fields
                .Select(field => field.Path)
                .Concat(assetClass.Groups.SelectMany(group => group.Paths)))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// Caminhos que se resolvem juntos com <paramref name="path"/> (o grupo dele, que o inclui);
    /// caminho fora de grupo se resolve sozinho.
    /// </summary>
    public IReadOnlyList<string> GroupOf(InstrumentKind kind, string path)
    {
        var groupId = Document.GroupId(kind.ToString(), path);
        if (groupId is null)
            return [path];

        var group = Document.Classes
            .Where(assetClass => assetClass.HasKind(kind.ToString()))
            .SelectMany(assetClass => assetClass.Groups)
            .FirstOrDefault(candidate => string.Equals(candidate.Id, groupId, StringComparison.Ordinal));
        return group?.Paths ?? [path];
    }
}
