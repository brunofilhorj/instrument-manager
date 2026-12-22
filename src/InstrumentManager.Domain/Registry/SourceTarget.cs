namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Recorte que uma fonte pode afetar, com o modo em que participa: caminhos do cadastro ou tipos de enriquecimento,
/// nunca os dois.
/// Lista de classes vazia vale para todas as classes; lista de prefixos vazia vale para o registro inteiro.
/// </summary>
public sealed record SourceTarget
{
    private const char PathSeparator = '.';

    public SourceTarget(IReadOnlyList<InstrumentKind> kinds, IReadOnlyList<string> pathPrefixes, SourceMode mode, IReadOnlyList<string>? enrichmentTypes = null)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        ArgumentNullException.ThrowIfNull(pathPrefixes);
        if (pathPrefixes.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Prefixo de caminho vazio.", nameof(pathPrefixes));
        if (enrichmentTypes is not null && (enrichmentTypes.Count == 0 || enrichmentTypes.Any(string.IsNullOrWhiteSpace)))
            throw new ArgumentException("Cite ao menos um tipo de enriquecimento, ou omita o campo.", nameof(enrichmentTypes));
        if (enrichmentTypes is not null && pathPrefixes.Count > 0)
            throw new ArgumentException("O alvo cita caminhos ou tipos de enriquecimento, nunca os dois.", nameof(enrichmentTypes));

        Kinds = kinds;
        PathPrefixes = pathPrefixes;
        Mode = mode;
        EnrichmentTypes = enrichmentTypes;
    }

    public IReadOnlyList<InstrumentKind> Kinds { get; }

    public IReadOnlyList<string> PathPrefixes { get; }

    public SourceMode Mode { get; }

    /// <summary><c>null</c>: o alvo é do cadastro e não libera enriquecimento.</summary>
    public IReadOnlyList<string>? EnrichmentTypes { get; }

    public bool CoversAllKinds => Kinds.Count == 0;

    public bool CoversAllPaths => EnrichmentTypes is null && PathPrefixes.Count == 0;

    public bool Covers(InstrumentKind kind) => CoversAllKinds || Kinds.Contains(kind);

    public bool CoversEnrichment(string type) =>
        EnrichmentTypes?.Contains(type, StringComparer.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Tamanho do prefixo mais longo que cobre o caminho; zero quando o alvo vale para o registro inteiro;
    /// <c>null</c> quando o alvo não cobre o caminho.
    /// </summary>
    public int? MatchLength(string path)
    {
        if (CoversAllPaths)
            return 0;

        var matches = PathPrefixes.Where(prefix => IsPrefixOf(prefix, path)).ToList();
        return matches.Count == 0 ? null : matches.Max(prefix => prefix.Length);
    }

    // O prefixo casa por segmento: "issuer" cobre "issuer.cnpj", mas não "issuerName".
    private static bool IsPrefixOf(string prefix, string path) =>
        path.StartsWith(prefix, StringComparison.Ordinal)
        && (path.Length == prefix.Length || path[prefix.Length] == PathSeparator);
}
