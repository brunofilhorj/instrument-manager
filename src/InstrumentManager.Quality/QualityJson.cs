using System.Text.Json;

namespace InstrumentManager.Quality;

internal static class QualityJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
