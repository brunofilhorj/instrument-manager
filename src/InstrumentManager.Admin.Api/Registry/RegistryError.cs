namespace InstrumentManager.Admin.Api.Registry;

/// <summary>Falha esperada de uma operação do Registry, com código estável para a API.</summary>
public sealed record RegistryError(string Code, string Message)
{
    public static RegistryError VersionNotFound(Guid versionId) =>
        new("registry.version-not-found", $"Versão '{versionId}' não encontrada.");

    public static RegistryError InvalidTransition(RegistryVersionStatus from, RegistryVersionStatus to) =>
        new("registry.invalid-transition", $"Transição de {from} para {to} não é permitida.");

    public static RegistryError SameAuthorAndReviewer(string actor) =>
        new("registry.four-eyes", $"'{actor}' propôs a mudança e não pode revisá-la.");

    public static RegistryError NotYetEffective(DateTimeOffset effectiveFrom) =>
        new("registry.not-yet-effective", $"A versão só vale a partir de {effectiveFrom:O}.");

    public static RegistryError MissingField(string field) =>
        new("registry.missing-field", $"'{field}' é obrigatório.");

    public static RegistryError InvalidContent(RegistryItemKind kind, string detail) =>
        new("registry.invalid-content", $"Conteúdo inválido para {kind}: {detail}");
}
