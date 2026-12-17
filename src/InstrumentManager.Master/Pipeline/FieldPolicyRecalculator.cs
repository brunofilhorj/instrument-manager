using InstrumentManager.Domain.Registry;
using InstrumentManager.Registry.Client;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// Recalcula o cadastro quando muda a política de campo (decisão 14 do design da Fase 1, caso 13 do
/// <c>04-survivorship.md</c>): a partir dos claims gravados, não do Landing, em lotes por <c>instrument_id</c>
/// com o cursor gravado a cada lote, numa transação por instrumento como no candidate. Só processa o recálculo
/// da versão em uso: com uma versão mais nova, para, e a rodada seguinte pede a nova com a base da anterior.
/// </summary>
public sealed class FieldPolicyRecalculator(
    IRegistryConfig<FieldPolicySet> policies,
    FieldPolicyRecalculationStore store,
    CandidateApplier applier,
    ILogger<FieldPolicyRecalculator> logger)
{
    public const int BatchSize = 100;

    /// <summary>Pede o recálculo da versão em uso, se ainda não foi pedido, e retoma o que estiver em andamento.</summary>
    public async Task<FieldPolicyRecalculationResult> RunAsync(CancellationToken cancellationToken)
    {
        await RequestVersionInUseAsync(cancellationToken);
        var recalculation = await store.RunningAsync(cancellationToken);
        if (recalculation is null || !IsVersionInUse(recalculation))
            return FieldPolicyRecalculationResult.None;

        return await RecalculateAsync(recalculation, cancellationToken);
    }

    // Com o padrão do código não há versão: o Registry nunca mudou a política, e não há o que recalcular.
    private async Task RequestVersionInUseAsync(CancellationToken cancellationToken)
    {
        if (policies.Version is not { } version)
            return;

        if (await store.RequestAsync(version, policies.Current, cancellationToken))
            logger.LogInformation("Field policy version {Version} requested a recalculation.", version);
    }

    private async Task<FieldPolicyRecalculationResult> RecalculateAsync(
        FieldPolicyRecalculation recalculation,
        CancellationToken cancellationToken)
    {
        var total = FieldPolicyRecalculationResult.None;
        while (IsVersionInUse(recalculation))
        {
            var instruments = await store.NextInstrumentsAsync(recalculation, BatchSize, cancellationToken);
            if (instruments.Count == 0)
            {
                await store.CompleteAsync(recalculation.Version, cancellationToken);
                logger.LogInformation(
                    "Field policy version {Version} recalculated: {Published} instruments published changes in this run.",
                    recalculation.Version,
                    total.Published);
                break;
            }

            total = Add(total, await RecalculateBatchAsync(recalculation, instruments, cancellationToken));
            recalculation = recalculation with { LastInstrumentId = instruments[^1] };
            await store.AdvanceAsync(recalculation.Version, instruments[^1], cancellationToken);
        }

        return total;
    }

    private async Task<FieldPolicyRecalculationResult> RecalculateBatchAsync(
        FieldPolicyRecalculation recalculation,
        IReadOnlyList<Guid> instruments,
        CancellationToken cancellationToken)
    {
        var published = 0;
        foreach (var instrumentId in instruments)
        {
            var result = await applier.RecalculateAsync(instrumentId, recalculation, cancellationToken);
            if (result.Published)
                published++;
        }

        return new FieldPolicyRecalculationResult(instruments.Count, published);
    }

    private bool IsVersionInUse(FieldPolicyRecalculation recalculation) => policies.Version == recalculation.Version;

    private static FieldPolicyRecalculationResult Add(FieldPolicyRecalculationResult total, FieldPolicyRecalculationResult batch) =>
        new(total.Recalculated + batch.Recalculated, total.Published + batch.Published);
}
