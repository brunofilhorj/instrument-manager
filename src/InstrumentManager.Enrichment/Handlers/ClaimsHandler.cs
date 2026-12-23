using System.Text.Json;
using InstrumentManager.Contracts;
using InstrumentManager.Messaging;
using InstrumentManager.Sdk.Enrichers;

namespace InstrumentManager.Enrichment.Handlers;

/// <summary>
/// For the types whose destination is the registry: the content maps field paths to values. Applied, it goes to the
/// Master as claims of the original source and competes in the survivorship like any other.
/// </summary>
public sealed class ClaimsHandler(string type) : IEnrichmentHandler
{
    // Changing it changes every id and breaks the deduplication.
    private static readonly Guid Namespace = new("0193f7d2-1b6c-7e40-9d3a-52c8f0e7a916");

    public string Type => type;

    public ValidationResult Validate(EnrichmentItem item, EnrichmentContext context)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Operation is EnrichmentOperation.Close)
            return ValidationResult.Invalid("Campo de cadastro não se retira com Close.");
        if (item.InstrumentIds.Count == 0)
            return ValidationResult.Invalid("Campo de cadastro precisa de um instrumento.");
        if (item.Payload.ValueKind is not JsonValueKind.Object)
            return ValidationResult.Invalid("O conteúdo deve ser um mapa de caminho para valor.");

        var problems = item.Payload.EnumerateObject()
            .Where(field => string.IsNullOrWhiteSpace(field.Name) || field.Value.ValueKind is JsonValueKind.Null)
            .Select(field => $"O campo '{field.Name}' precisa de caminho e valor.")
            .ToArray();
        return problems.Length == 0 ? ValidationResult.Valid : ValidationResult.Invalid(problems);
    }

    public async Task ApplyAsync(EnrichmentItem item, IEnrichmentTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(transaction);
        var claims = item.Payload.EnumerateObject()
            .Select(field => new CandidateClaim(field.Name, field.Value, ValidFrom: null, Confidence: null))
            .ToArray();
        foreach (var instrumentId in item.InstrumentIds)
        {
            await transaction.EnqueueAsync(
                EventTypes.InstrumentCandidate,
                instrumentId,
                new InstrumentCandidate(instrumentId, item.SourceId, item.ObservedAt, MatchScore: 1, claims, Identifiers: []),
                cancellationToken,
                // The same content observed later is another claim, with its own date.
                NameBasedEventId.Create(Namespace, $"{item.ItemId}\n{instrumentId}\n{item.ObservedAt.UtcTicks}"));
        }
    }
}
