using InstrumentManager.Domain;

namespace InstrumentManager.Master.Persistence;

/// <summary>
/// Instrumento novo com conflito crítico fica Pending e não entra no check antigo.
/// </summary>
public static class MasterMigrationV003
{
    public const int Version = 3;

    public const string Name = "instrument_pending_status";

    public static string Up { get; } = Build();

    private static string Build()
    {
        var statuses = string.Join(", ", Enum.GetValues<InstrumentStatus>().Select(status => $"'{status}'"));
        return $"""
            ALTER TABLE instrument DROP CONSTRAINT IF EXISTS ck_instrument_status;
            ALTER TABLE instrument ADD CONSTRAINT ck_instrument_status CHECK (status IN ({statuses}));
            """;
    }
}
