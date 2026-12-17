namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Recorte do cadastro que uma fonte pode afetar, com o modo em que participa.
/// Lista de classes vazia vale para todas as classes; lista de prefixos vazia vale para o registro inteiro.
/// </summary>
public sealed record SourceTarget
{
    private const char PathSeparator = '.';

    public SourceTarget(IReadOnlyList<InstrumentKind> kinds, IReadOnlyList<string> pathPrefixes, SourceMode mode)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        ArgumentNullException.ThrowIfNull(pathPrefixes);
        if (pathPrefixes.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Prefixo de caminho vazio.", nameof(pathPrefixes));

        Kinds = kinds;
        PathPrefixes = pathPrefixes;
        Mode = mode;
    }

    public IReadOnlyList<InstrumentKind> Kinds { get; }

    public IReadOnlyList<string> PathPrefixes { get; }

    public SourceMode Mode { get; }

    public bool CoversAllKinds => Kinds.Count == 0;

    public bool CoversAllPaths => PathPrefixes.Count == 0;

    public bool Covers(InstrumentKind kind) => CoversAllKinds || Kinds.Contains(kind);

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
