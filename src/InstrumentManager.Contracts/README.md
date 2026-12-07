# InstrumentManager.Contracts

Eventos, DTOs e schemas compartilhados. O envelope é o mesmo em todos os tópicos. O consumidor externo referencia só este projeto.

A Fase 0 ainda não tem esses tipos no assembly. O contrato abaixo é o de [`docs/spec/09-eventos.md`](../../docs/spec/09-eventos.md).

## Quando usar

No produtor que publica um fato e no consumidor que desserializa o mesmo fato. Campo novo entra opcional, com compatibilidade para trás.

## Quando não usar

Não coloque survivorship, mapeador de fornecedor nem acesso a banco aqui. O núcleo e o adaptador ficam em `Domain` e `Sources`.

## Componentes

`EventEnvelope<T>` carrega identidade do evento, assunto, os dois relógios do fato (`OccurredAt`) e a correlação com o lote de origem. `InstrumentUpdated` é a mudança consolidada: versão, caminho, valor anterior, valor novo e o resultado da survivorship.

```csharp
public sealed record EventEnvelope<T>(
    string EventId, string Type, int SchemaVersion, string Subject,
    DateTimeOffset OccurredAt, string? CorrelationId, string? CausationId, T Data);

public sealed record InstrumentUpdated(
    string InstrumentId, long Version, DateTimeOffset RecordedAt,
    IReadOnlyList<FieldChange> Changes);

public sealed record FieldChange(
    string Path, JsonElement? Old, JsonElement? New,
    ResolutionOutcome Outcome, string WinningSourceId);
```

A chave de partição é o `InstrumentId`. `im.instrument.events.v1` leva a mudança. `im.instrument.state.v1` leva o registro completo, compactado por chave. Entrega ao menos uma vez: o consumidor deduplica por `EventId`.

```csharp
var updated = new EventEnvelope<InstrumentUpdated>(
    eventId, "instrument.updated", schemaVersion: 1, instrumentId,
    occurredAt, correlationId: batchId, causationId: null,
    new InstrumentUpdated(instrumentId, version, recordedAt, changes));
```
