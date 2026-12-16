using InstrumentManager.Contracts;

namespace InstrumentManager.Master.ReadModel;

/// <summary>
/// O que o Master sabe ao fim de uma aplicação de candidato e a projeção precisa refletir.
/// </summary>
/// <param name="InstrumentId">Instrumento projetado.</param>
/// <param name="Version">Versões publicadas até aqui (created + updated). Zero enquanto não publicado.</param>
/// <param name="Outcomes">Desfecho da survivorship por caminho nesta rodada.</param>
/// <param name="ProjectedAt">Instante da projeção, no relógio do sistema.</param>
public sealed record ReadModelUpdate(
    Guid InstrumentId,
    long Version,
    IReadOnlyDictionary<string, ResolutionOutcome> Outcomes,
    DateTimeOffset ProjectedAt);
