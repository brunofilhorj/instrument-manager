# Contrato .NET

## Fontes: um contrato, vários transportes

Kafka, RabbitMQ, SQS, REST, arquivo e banco implementam a mesma interface. O adaptador só entrega o payload bruto; quem entende o formato é o mapeador.

```
public interface IInstrumentSource
{
    string SourceId { get; }
    SourceCapabilities Capabilities { get; }   // Push, Pull, Snapshot, Delta, Backfill
    Task StartAsync(ISourceContext ctx, CancellationToken ct);
    Task StopAsync(CancellationToken ct);
    Task<SourceHealth> CheckHealthAsync(CancellationToken ct);
}

public interface ISourceContext
{
    // Conclui só depois de gravar no Landing. O adaptador confirma (ack) a mensagem depois disso.
    ValueTask PublishAsync(RawEnvelope envelope, CancellationToken ct);
    ICheckpointStore Checkpoints { get; }
}

public sealed record RawEnvelope(
    string SourceId, string BatchId, string Format,
    ReadOnlyMemory<byte> Payload, DateTimeOffset ReceivedAt,
    string? ExternalOffset, IReadOnlyDictionary<string, string> Headers);
```

## Mapeador: payload bruto vira claims

Função pura e testável com arquivos de exemplo. Mapeamentos simples podem ser declarativos (JSON/YAML); os complexos são classes C#.

```
public interface IInstrumentMapper
{
    string Format { get; }   // ex.: fornecedor-a.csv.v2
    IAsyncEnumerable<InstrumentClaimSet> MapAsync(RawEnvelope raw, CancellationToken ct);
}

public sealed record InstrumentClaimSet(
    InstrumentKind Kind, IReadOnlyList<IdentifierRef> Identifiers,
    IReadOnlyList<Claim> Claims, DateTimeOffset ObservedAt,
    IReadOnlyList<PriceObservation>? Prices = null);

public sealed record Claim(string Path, JsonElement Value, DateTimeOffset? ValidFrom, double? Confidence);
```

## Enriquecimento

Contrato único da esteira (Fase 2.1). Serve a qualquer tipo e não cita o produtor. A partir dela, o `Prices` sai do `InstrumentClaimSet` e o mapeador devolve claims, itens de enriquecimento ou o motivo do descarte.

```
public sealed record EnrichmentSubmission(
    string SourceId, string Type, int SchemaVersion, string ItemKey,
    EnrichmentOperation Operation,                    // Upsert | Close
    IReadOnlyList<EnrichmentReference> References,
    DateTimeOffset ObservedAt, JsonElement Payload);

public sealed record EnrichmentReference(
    string RefId, IReadOnlyList<IdentifierRef> Identifiers, bool Required);

public interface IEnrichmentHandler
{
    string Type { get; }
    ValidationResult Validate(EnrichmentItem item, EnrichmentContext context);   // pura
    Task ApplyAsync(EnrichmentItem item, IEnrichmentTransaction tx, CancellationToken ct);
}
```

## Enriquecedor calculado e registro

O `IFacetEnricher` (Fase 3) calcula uma análise a partir de outros dados e entrega o resultado pela mesma esteira.

```
public interface IFacetEnricher
{
    string Facet { get; }
    int Version { get; }
    IReadOnlyCollection<string> DependsOn { get; }   // forma o DAG de enriquecimento
    Task<FacetResult?> EnrichAsync(EnrichmentContext ctx, CancellationToken ct);
}

services.AddInstrumentSources(s => s
    .AddKafka("enriquecimento", o => o.Topic = "im.enrichment.inbound.v1")
    .AddRestPolling("fornecedor-a", o => o.Interval = TimeSpan.FromMinutes(15))
    .AddFileDrop("escritorio-b", o => o.Path = "sftp://parceiros/b")
    .AddDbPolling("legado", o => o.Query = "..."));
```

Regras do contrato: entrega ao menos uma vez com idempotência (`BatchId` = hash do payload + offset externo); ack só depois do Landing durável; checkpoints no Registry. Bibliotecas de apoio: Confluent.Kafka, RabbitMQ.Client e AWSSDK.SQS.
