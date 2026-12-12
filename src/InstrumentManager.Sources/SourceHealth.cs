namespace InstrumentManager.Sources;

public enum SourceHealthStatus
{
    Healthy,
    Degraded,
    Unhealthy,
}

public sealed record SourceHealth(SourceHealthStatus Status, string? Detail)
{
    public static SourceHealth Healthy(string? detail = null) => new(SourceHealthStatus.Healthy, detail);

    public static SourceHealth Degraded(string detail) => new(SourceHealthStatus.Degraded, Required(detail));

    public static SourceHealth Unhealthy(string detail) => new(SourceHealthStatus.Unhealthy, Required(detail));

    private static string Required(string detail) =>
        string.IsNullOrWhiteSpace(detail)
            ? throw new ArgumentException("Detalhe de saúde vazio.", nameof(detail))
            : detail;
}
