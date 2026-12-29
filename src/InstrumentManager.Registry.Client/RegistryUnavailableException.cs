namespace InstrumentManager.Registry.Client;

/// <summary>O Registry não respondeu. O host segue com a cópia local ou o padrão do código.</summary>
public sealed class RegistryUnavailableException(Exception innerException)
    : Exception($"Registry unavailable: {innerException.Message}", innerException);
