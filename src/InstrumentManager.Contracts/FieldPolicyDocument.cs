using System.Text.Json.Serialization;

namespace InstrumentManager.Contracts;

public sealed record FieldPolicyDocument(
    [property: JsonPropertyName("schemaVersion")] int SchemaVersion,
    [property: JsonPropertyName("sourceOrder")] IReadOnlyList<string> SourceOrder,
    [property: JsonPropertyName("defaults")] FieldPolicyDefaults Defaults,
    [property: JsonPropertyName("classes")] IReadOnlyList<FieldPolicyClass> Classes)
{
    public FieldPolicy PolicyFor(string kind, string path)
    {
        var entry = FindField(kind, path);
        if (entry is null)
        {
            return new FieldPolicy(
                path,
                Defaults.Criticality,
                SourceOrder,
                Defaults.MaxAge,
                Defaults.MinConfidence,
                Defaults.Tolerance,
                Defaults.Strategy,
                Defaults.Mutability);
        }

        return new FieldPolicy(
            path,
            entry.Criticality ?? Defaults.Criticality,
            entry.SourceOrder ?? SourceOrder,
            entry.MaxAge ?? Defaults.MaxAge,
            entry.MinConfidence ?? Defaults.MinConfidence,
            entry.Tolerance ?? Defaults.Tolerance,
            entry.Strategy ?? Defaults.Strategy,
            entry.Mutability ?? Defaults.Mutability);
    }

    public string? GroupId(string kind, string path)
    {
        EnsureKind(kind);
        foreach (var assetClass in Classes)
        {
            if (!assetClass.HasKind(kind))
                continue;

            foreach (var group in assetClass.Groups)
            {
                if (group.Paths.Contains(path, StringComparer.Ordinal))
                    return group.Id;
            }
        }

        return null;
    }

    private FieldPolicyOverride? FindField(string kind, string path)
    {
        EnsureKind(kind);
        FieldPolicyOverride? found = null;
        foreach (var assetClass in Classes)
        {
            if (!assetClass.HasKind(kind))
                continue;

            foreach (var field in assetClass.Fields)
            {
                if (!string.Equals(field.Path, path, StringComparison.Ordinal))
                    continue;

                if (found is not null)
                    throw new InvalidOperationException(
                        $"Semente de FieldPolicy inválida: caminho '{path}' repetido para o kind '{kind}'.");

                found = field;
            }
        }

        return found;
    }

    private void EnsureKind(string kind)
    {
        if (Classes.Any(assetClass => assetClass.HasKind(kind)))
            return;

        throw new ArgumentException($"Kind '{kind}' não está na semente de FieldPolicy.", nameof(kind));
    }
}

public sealed record FieldPolicyDefaults(
    [property: JsonPropertyName("criticality")] Criticality Criticality,
    [property: JsonPropertyName("maxAge")] TimeSpan? MaxAge,
    [property: JsonPropertyName("minConfidence")] double MinConfidence,
    [property: JsonPropertyName("tolerance")] decimal? Tolerance,
    [property: JsonPropertyName("strategy")] SurvivorshipStrategy Strategy,
    [property: JsonPropertyName("mutability")] Mutability Mutability);

public sealed record FieldPolicyClass(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("kinds")] IReadOnlyList<string> Kinds,
    [property: JsonPropertyName("fields")] IReadOnlyList<FieldPolicyOverride> Fields,
    [property: JsonPropertyName("groups")] IReadOnlyList<FieldGroup> Groups)
{
    public bool HasKind(string kind) =>
        Kinds.Contains(kind, StringComparer.Ordinal);
}

public sealed record FieldPolicyOverride(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("criticality")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Criticality? Criticality = null,
    [property: JsonPropertyName("sourceOrder")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<string>? SourceOrder = null,
    [property: JsonPropertyName("maxAge")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    TimeSpan? MaxAge = null,
    [property: JsonPropertyName("minConfidence")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    double? MinConfidence = null,
    [property: JsonPropertyName("tolerance")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    decimal? Tolerance = null,
    [property: JsonPropertyName("strategy")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    SurvivorshipStrategy? Strategy = null,
    [property: JsonPropertyName("mutability")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Mutability? Mutability = null);

public sealed record FieldGroup(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("paths")] IReadOnlyList<string> Paths);
