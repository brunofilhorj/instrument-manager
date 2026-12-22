namespace InstrumentManager.Quality.Persistence;

/// <summary>Nome do instrumento na issue, vindo do <c>dq.conflict-detected</c> v3, para a fila mostrar o que é o UUID.</summary>
public static class QualityMigrationV003
{
    public const int Version = 3;

    public const string Name = "issue_instrument_name";

    public static string Up { get; } =
        """
        ALTER TABLE issue
            ADD COLUMN instrument_name text NULL;
        """;
}
