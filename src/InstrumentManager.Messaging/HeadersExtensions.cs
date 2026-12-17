using System.Text;
using Confluent.Kafka;

namespace InstrumentManager.Messaging;

/// <summary>
/// Cabeçalhos Kafka como texto UTF-8.
/// </summary>
public static class HeadersExtensions
{
    public static void AddString(this Headers headers, string name, string value) =>
        headers.Add(name, Encoding.UTF8.GetBytes(value));

    public static string? GetString(this Headers? headers, string name) =>
        headers is not null && headers.TryGetLastBytes(name, out var bytes)
            ? Encoding.UTF8.GetString(bytes)
            : null;

    public static Headers Copy(this Headers? headers)
    {
        var copy = new Headers();
        foreach (var header in headers ?? [])
            copy.Add(header.Key, header.GetValueBytes());
        return copy;
    }
}
