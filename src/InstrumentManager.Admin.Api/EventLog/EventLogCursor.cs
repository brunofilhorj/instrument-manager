using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace InstrumentManager.Admin.Api.EventLog;

/// <summary>
/// Position after the last entry of a page: its time and id, the same order the page uses.
/// Opaque to the client (base64url).
/// </summary>
public sealed record EventLogCursor(DateTimeOffset OccurredAt, string Id)
{
    public string Encode() =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{OccurredAt.UtcTicks.ToString(CultureInfo.InvariantCulture)}|{Id}"));

    public static EventLogCursor? TryDecode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        try
        {
            var text = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(value));
            var separator = text.IndexOf('|', StringComparison.Ordinal);
            if (separator <= 0 || !long.TryParse(text[..separator], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks))
                return null;

            return new EventLogCursor(new DateTimeOffset(ticks, TimeSpan.Zero), text[(separator + 1)..]);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
