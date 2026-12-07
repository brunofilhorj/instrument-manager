using System.Text.Json;

namespace InstrumentManager.Contracts;

public static class FieldPolicySeed
{
    public const int SchemaVersion = 1;

    public const string ResourceName = "InstrumentManager.Contracts.Policy.field-policy.v1.json";

    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static FieldPolicyDocument Load()
    {
        using var stream = Open();
        return Load(stream);
    }

    public static FieldPolicyDocument Load(Stream utf8Json)
    {
        var document = JsonSerializer.Deserialize<FieldPolicyDocument>(utf8Json, JsonOptions)
            ?? throw new InvalidOperationException("Semente de FieldPolicy vazia.");
        Validate(document);
        return document;
    }

    public static string Serialize(FieldPolicyDocument document)
    {
        Validate(document);
        return JsonSerializer.Serialize(document, JsonOptions);
    }

    public static void Validate(FieldPolicyDocument document)
    {
        if (document.SchemaVersion != SchemaVersion)
            throw new InvalidOperationException(
                $"Semente de FieldPolicy com schemaVersion {document.SchemaVersion}; esperado {SchemaVersion}.");

        if (document.SourceOrder.Count == 0 || document.SourceOrder.Any(string.IsNullOrWhiteSpace))
            throw new InvalidOperationException("Semente de FieldPolicy sem sourceOrder.");

        var classNames = new HashSet<string>(StringComparer.Ordinal);
        var kindPaths = new HashSet<string>(StringComparer.Ordinal);

        foreach (var assetClass in document.Classes)
        {
            if (string.IsNullOrWhiteSpace(assetClass.Name) || !classNames.Add(assetClass.Name))
                throw new InvalidOperationException(
                    $"Semente de FieldPolicy com classe ausente ou repetida ('{assetClass.Name}').");

            if (assetClass.Kinds.Count == 0 || assetClass.Kinds.Any(string.IsNullOrWhiteSpace))
                throw new InvalidOperationException(
                    $"Classe '{assetClass.Name}' sem kinds.");

            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in assetClass.Fields)
            {
                if (string.IsNullOrWhiteSpace(field.Path) || !paths.Add(field.Path))
                    throw new InvalidOperationException(
                        $"Classe '{assetClass.Name}' com caminho ausente ou repetido ('{field.Path}').");

                foreach (var kind in assetClass.Kinds)
                {
                    if (!kindPaths.Add(kind + "\n" + field.Path))
                        throw new InvalidOperationException(
                            $"Caminho '{field.Path}' repetido para o kind '{kind}'.");
                }
            }

            var groupIds = new HashSet<string>(StringComparer.Ordinal);
            var groupedPaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in assetClass.Groups)
            {
                if (string.IsNullOrWhiteSpace(group.Id) || !groupIds.Add(group.Id))
                    throw new InvalidOperationException(
                        $"Classe '{assetClass.Name}' com grupo ausente ou repetido ('{group.Id}').");

                if (group.Paths.Count < 2)
                    throw new InvalidOperationException(
                        $"Grupo '{group.Id}' precisa de ao menos dois caminhos.");

                foreach (var path in group.Paths)
                {
                    if (!paths.Contains(path))
                        throw new InvalidOperationException(
                            $"Grupo '{group.Id}' cita o caminho '{path}', que não está na classe '{assetClass.Name}'.");

                    if (!groupedPaths.Add(path))
                        throw new InvalidOperationException(
                            $"Caminho '{path}' está em mais de um grupo da classe '{assetClass.Name}'.");
                }
            }
        }
    }

    private static Stream Open()
    {
        return typeof(FieldPolicySeed).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Recurso ausente: {ResourceName}.");
    }
}
