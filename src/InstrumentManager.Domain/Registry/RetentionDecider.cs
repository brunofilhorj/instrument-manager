namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Decide se um lote do Landing permanece. Função pura: último da chave e claim vigente sempre ficam;
/// flag nula conta como mudança cadastral; prazo zero guarda tudo.
/// </summary>
public static class RetentionDecider
{
    public static bool Keep(LandingBatchRetention batch, SourceRetention policy, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(policy);

        if (batch.IsLatestOfKey || batch.ReferencedByCurrentClaim)
            return true;

        var days = batch.CadastralChange is false
            ? policy.BatchWithoutCadastralChangeDays
            : policy.BatchWithCadastralChangeDays;
        if (days == 0)
            return true;

        return batch.RecordedAt >= now.AddDays(-days);
    }
}
