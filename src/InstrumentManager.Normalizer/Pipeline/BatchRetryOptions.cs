using System.Globalization;

namespace InstrumentManager.Normalizer.Pipeline;

/// <summary>
/// How many times a failing batch is tried before quarantine, and the wait before the second attempt.
/// The wait doubles after each failure.
/// </summary>
public sealed record BatchRetryOptions(int MaxAttempts, TimeSpan InitialDelay)
{
    public const string Section = "Normalizer:Retry";

    public static readonly BatchRetryOptions Default = new(5, TimeSpan.FromSeconds(30));

    // Bounds the exponent: a high MaxAttempts must not overflow the wait.
    private static readonly TimeSpan MaxDelay = TimeSpan.FromHours(1);

    public static BatchRetryOptions From(IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(section);

        var maxAttempts = Default.MaxAttempts;
        var configuredAttempts = section[nameof(MaxAttempts)];
        if (!string.IsNullOrWhiteSpace(configuredAttempts)
            && (!int.TryParse(configuredAttempts, NumberStyles.None, CultureInfo.InvariantCulture, out maxAttempts) || maxAttempts < 1))
        {
            throw new InvalidOperationException($"{Section}:{nameof(MaxAttempts)} '{configuredAttempts}' inválido. Use um inteiro a partir de 1.");
        }

        var initialDelay = Default.InitialDelay;
        var configuredDelay = section[nameof(InitialDelay)];
        if (!string.IsNullOrWhiteSpace(configuredDelay)
            && (!TimeSpan.TryParse(configuredDelay, CultureInfo.InvariantCulture, out initialDelay) || initialDelay <= TimeSpan.Zero))
        {
            throw new InvalidOperationException($"{Section}:{nameof(InitialDelay)} '{configuredDelay}' inválido. Use um intervalo positivo, como 00:00:30.");
        }

        return new BatchRetryOptions(maxAttempts, initialDelay);
    }

    /// <summary>Wait after the given number of failed attempts, or null when they are exhausted.</summary>
    public TimeSpan? DelayAfter(int attempts)
    {
        if (attempts >= MaxAttempts)
            return null;

        var seconds = InitialDelay.TotalSeconds * Math.Pow(2, attempts - 1);
        return seconds >= MaxDelay.TotalSeconds ? MaxDelay : TimeSpan.FromSeconds(seconds);
    }
}
