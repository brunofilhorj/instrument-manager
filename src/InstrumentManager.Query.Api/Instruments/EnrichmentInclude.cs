using InstrumentManager.Domain.Registry;
using InstrumentManager.Registry.Client;

namespace InstrumentManager.Query.Api.Instruments;

/// <summary>What <c>include=</c> asks for, checked against the types in the Registry and the audience of the caller.</summary>
/// <param name="Types">Registered names of the types the caller may read. Null when nothing was asked.</param>
/// <param name="Error">Why the request is invalid.</param>
public sealed record EnrichmentInclude(IReadOnlyList<string>? Types, string? Error)
{
    /// <summary>Every type the caller may read whose content does not already come in the fields.</summary>
    public const string All = "*";

    public static EnrichmentInclude Parse(
        string? include,
        DateOnly? asOf,
        string? audience,
        IRegistryCollection<EnrichmentType> types)
    {
        ArgumentNullException.ThrowIfNull(types);
        if (include is null)
            return new EnrichmentInclude(null, null);

        var names = include.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0)
            return Invalid("Informe ao menos um tipo de enriquecimento.");
        if (asOf is not null)
            return Invalid("Enriquecimento só tem a visão atual: não combine com asOf.");

        if (names is [All])
            return new EnrichmentInclude(ReadableTypes(audience, types), null);

        var allowed = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (types.Find(name)?.Current is not { } type)
                return Invalid($"Tipo '{name}' não está registrado.");
            if (type.Destination is EnrichmentDestination.Claims)
                return Invalid($"O conteúdo do tipo '{type.Name}' sai nos campos do instrumento, não em include.");

            // Leaving the type out, instead of refusing, does not break who asks for several at once.
            if (audience is not null && type.Audiences.Contains(audience, StringComparer.Ordinal))
                allowed.Add(type.Name);
        }

        return new EnrichmentInclude(allowed.ToArray(), null);
    }

    private static string[] ReadableTypes(string? audience, IRegistryCollection<EnrichmentType> types) =>
        types.All
            .Select(type => type.Current)
            .Where(type => type.Destination is not EnrichmentDestination.Claims
                && audience is not null
                && type.Audiences.Contains(audience, StringComparer.Ordinal))
            .Select(type => type.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static EnrichmentInclude Invalid(string error) => new(null, error);
}
