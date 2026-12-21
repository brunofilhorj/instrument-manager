namespace InstrumentManager.Domain.Registry;

/// <summary>
/// Lote do Landing visto pela retenção: quando foi gravado, se mudou o cadastro e as proteções
/// (último da chave e referência de claim vigente).
/// </summary>
public sealed record LandingBatchRetention(
    DateTimeOffset RecordedAt,
    bool? CadastralChange,
    bool IsLatestOfKey,
    bool ReferencedByCurrentClaim);
