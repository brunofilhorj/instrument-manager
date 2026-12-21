using InstrumentManager.Contracts;
using InstrumentManager.Registry.Client;

namespace InstrumentManager.Master.Pipeline;

/// <summary>
/// O que provocou os eventos gravados na outbox: vira <c>causation_id</c> e <c>correlation_id</c>.
/// </summary>
public sealed record OutboxCause(string CausationId, string? CorrelationId)
{
    /// <summary>O candidate aplicado; o <c>CorrelationId</c> dele é o lote do Landing.</summary>
    public static OutboxCause Of(EventEnvelope<InstrumentCandidate> candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return new OutboxCause(candidate.EventId, candidate.CorrelationId);
    }

    /// <summary>
    /// A versão da política de campo que motivou o recálculo (<c>FieldPolicySet/default@3</c>). Sem correlação:
    /// o <c>correlation_id</c> da outbox é o lote do Landing, que o <c>reproject --instrument</c> relê.
    /// </summary>
    public static OutboxCause ForFieldPolicy(int version) =>
        new($"{RegistryItems.FieldPolicySet.Key}@{version}", CorrelationId: null);

    /// <summary>A decisão de curadoria que o Master está aplicando.</summary>
    public static OutboxCause ForResolution(EventEnvelope<DqResolved> resolution)
    {
        ArgumentNullException.ThrowIfNull(resolution);
        return new OutboxCause(resolution.EventId, resolution.CorrelationId);
    }

    /// <summary>A expiração de um override, sem lote de origem.</summary>
    public static OutboxCause ForExpiry(Guid instrumentId, DateTimeOffset asOf) =>
        new($"curation-expiry:{instrumentId:D}:{asOf:O}", CorrelationId: null);
}
