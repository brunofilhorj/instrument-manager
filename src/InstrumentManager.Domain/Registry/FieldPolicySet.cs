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
}
