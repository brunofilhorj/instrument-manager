# InstrumentManager.Master

Worker da fonte da verdade. Grava claims, aplica a survivorship por campo, guarda o histórico nos dois relógios e publica `instrument.created`, `instrument.updated` e `instrument.status-changed` pela outbox. A cada versão publicada grava também o `instrument.state` (registro completo lido da projeção de leitura, para o tópico compactado `im.instrument.state.v1`); instrumento Pending não emite state.

Consome `instrument.candidate` da `candidate_inbox` ou do Kafka (`Master:CandidateTransport`), idempotente por `EventId`, e publica a outbox no Kafka em Avro com `Master:Kafka:Enabled`. O engine é `ISurvivorshipEngine`, em `InstrumentManager.Domain`, chamado dentro da transação que também grava a outbox. PostgreSQL é o banco. O desenho está em [`docs/spec/04-survivorship.md`](../../docs/spec/04-survivorship.md).

## Quando usar

Para persistir o valor consolidado e emitir o fato que Query API, preço e facetas consomem. Reprocessar a partir do Landing recalcula por aqui, porque a decisão é determinística.

## Quando não usar

Não leia o payload do fornecedor e não sirva a consulta. A Query API tem modelo de leitura próprio. Campo que muda todo dia fica fora do hash cadastral.

## Componentes

```csharp
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
```

```csharp
var result = engine.Resolve(new ResolveInput(
    instrumentId, path, claims, current, policy, asOf));

await store.SaveAsync(result, cancellationToken);

if (result.Next is not null && result.Outcome is not ResolutionOutcome.Held and not ResolutionOutcome.Pending)
{
    await outbox.EnqueueAsync(
        new InstrumentUpdated(instrumentId, version, recordedAt, changes),
        cancellationToken);
}
```

`ValidFrom`/`ValidTo` dizem quando o valor vale no mercado. `RecordedAt` diz quando o sistema soube. `Held` e `Pending` não entram no evento de atualização do valor publicado.

## Modelo de leitura

Na mesma transação do outbox, o `InstrumentReadProjector` refaz a projeção do instrumento em `instrument_read` (kind, status, version e campos em Held), `instrument_read_field` (cópia do histórico de `resolved_field`) e `instrument_read_alias` (cópia de `instrument_aliases`). A Query API lê só essas tabelas. A projeção só é refeita quando o candidato grava claim ou muda campo. Um alias novo sem claim novo aparece na próxima aplicação.

O `Worker` de hoje é o template do Worker Service e ainda não abre transação nem outbox.
