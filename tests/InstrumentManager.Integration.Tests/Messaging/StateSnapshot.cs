using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Query.Api.Instruments;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// O que precisa coincidir entre o state e a Query API, num formato comparável por valor.
/// </summary>
internal sealed record StateSnapshot(string Json)
{
    public static StateSnapshot Of(InstrumentView view) =>
        From(
            view.Kind,
            view.Status,
            view.Version,
            view.IsPending,
            view.HeldFields,
            view.Fields,
            view.Aliases.Select(alias => (alias.IdType, alias.IdValue, alias.SourceSystem)));

    public static StateSnapshot Of(InstrumentState state) =>
        From(
            state.Kind,
            state.Status,
            state.Version,
            state.IsPending,
            state.HeldFields,
            state.Fields.ToDictionary(field => field.Path, field => field.Value),
            state.Aliases.Select(alias => (alias.IdType, alias.IdValue, alias.SourceSystem)));

    private static StateSnapshot From(
        string kind,
        string status,
        long version,
        bool isPending,
        IReadOnlyList<string> heldFields,
        IReadOnlyDictionary<string, JsonElement> fields,
        IEnumerable<(string IdType, string IdValue, string SourceSystem)> aliases) =>
        new(JsonSerializer.Serialize(new
        {
            kind,
            status,
            version,
            isPending,
            heldFields,
            fields = new SortedDictionary<string, JsonElement>(fields.ToDictionary(), StringComparer.Ordinal),
            aliases = aliases.Order().Select(alias => $"{alias.IdType}:{alias.IdValue}:{alias.SourceSystem}"),
        }));
}
