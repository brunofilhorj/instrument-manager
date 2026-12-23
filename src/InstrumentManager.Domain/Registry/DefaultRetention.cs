namespace InstrumentManager.Domain.Registry;

/// <summary>Prazos do Landing, em dias, para fonte sem entrada própria na <see cref="RetentionPolicy"/>. Zero guarda tudo.</summary>
public sealed record DefaultRetention
{
    public DefaultRetention(int batchWithCadastralChangeDays, int batchWithoutCadastralChangeDays)
    {
        BatchWithCadastralChangeDays = RetentionDays.NonNegative(batchWithCadastralChangeDays, nameof(batchWithCadastralChangeDays));
        BatchWithoutCadastralChangeDays = RetentionDays.NonNegative(batchWithoutCadastralChangeDays, nameof(batchWithoutCadastralChangeDays));
    }

    public int BatchWithCadastralChangeDays { get; }

    public int BatchWithoutCadastralChangeDays { get; }

    public static DefaultRetention KeepAll { get; } = new(RetentionDays.KeepAll, RetentionDays.KeepAll);

    public SourceRetention For(string sourceId) => new(sourceId, BatchWithCadastralChangeDays, BatchWithoutCadastralChangeDays);
}
