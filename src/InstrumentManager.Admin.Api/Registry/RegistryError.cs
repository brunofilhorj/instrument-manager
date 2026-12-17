namespace InstrumentManager.Admin.Api.Registry;

/// <summary>Falha esperada de uma operação do Registry, com código estável para a API.</summary>
public sealed record RegistryError(string Code, string Message)
{
    public const string VersionNotFoundCode = "registry.version-not-found";
    public const string InvalidTransitionCode = "registry.invalid-transition";
    public const string FourEyesCode = "registry.four-eyes";
    public const string NotYetEffectiveCode = "registry.not-yet-effective";
    public const string MissingFieldCode = "registry.missing-field";
    public const string InvalidContentCode = "registry.invalid-content";

    public static RegistryError VersionNotFound(Guid versionId) =>
        new(VersionNotFoundCode, $"Versão '{versionId}' não encontrada.");

    public static RegistryError InvalidTransition(RegistryVersionStatus from, RegistryVersionStatus to) =>
        new(InvalidTransitionCode, $"Transição de {from} para {to} não é permitida.");

    public static RegistryError SameAuthorAndReviewer(string actor) =>
        new(FourEyesCode, $"'{actor}' propôs a mudança e não pode revisá-la.");

    public static RegistryError NotYetEffective(DateTimeOffset effectiveFrom) =>
        new(NotYetEffectiveCode, $"A versão só vale a partir de {effectiveFrom:O}.");

    public static RegistryError MissingField(string field) =>
        new(MissingFieldCode, $"'{field}' é obrigatório.");

    public static RegistryError InvalidContent(RegistryItemKind kind, string detail) =>
        new(InvalidContentCode, $"Conteúdo inválido para {kind}: {detail}");
}
