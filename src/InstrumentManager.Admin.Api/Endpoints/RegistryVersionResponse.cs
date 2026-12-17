using System.Text.Json;
using InstrumentManager.Admin.Api.Registry;

namespace InstrumentManager.Admin.Api.Endpoints;

/// <summary>Versão como a API devolve: o conteúdo vai como JSON, não como texto.</summary>
public sealed record RegistryVersionResponse(
    Guid VersionId,
    Guid ItemId,
    RegistryItemKind Kind,
    string Key,
    int Version,
    RegistryVersionStatus Status,
    JsonElement Content,
    string Author,
    string Reason,
    string? Approver,
    string? ReviewReason,
    DateTimeOffset? EffectiveFrom,
    DateTimeOffset CreatedAt)
{
    public static RegistryVersionResponse From(RegistryVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        using var content = JsonDocument.Parse(version.Content);
        return new RegistryVersionResponse(
            version.VersionId, version.ItemId, version.Kind, version.Key, version.Number, version.Status,
            content.RootElement.Clone(), version.Author, version.Reason, version.Approver, version.ReviewReason,
            version.EffectiveFrom, version.CreatedAt);
    }
}
