# InstrumentManager.Contracts

Eventos, DTOs e schemas compartilhados. O envelope é o mesmo em todos os tópicos. O consumidor externo referencia só este projeto.

A Fase 0 publica os eventos do catálogo em [`docs/spec/09-eventos.md`](../../docs/spec/09-eventos.md): `RawReceived`, `RawStored`, `InstrumentCandidate`, `InstrumentCreated`, `InstrumentUpdated`, `InstrumentStatusChanged`, `DqConflictDetected` e `DqResolved`. A Fase 1 acrescenta `InstrumentState`, o registro completo do instrumento (campos por caminho, aliases, `version`, `isPending` e `heldFields`), e `DqShadowDivergenceDetected`, que compara o resultado Active com o resultado incluindo Shadow sem alterar o cadastro. O evento Shadow leva `InstrumentId`, `Path`, `SourceId`, os valores Active e Shadow e o outcome resultante, no tópico `im.dq.v1`. O Admin.Api publica no `im.admin.v1` o `SourceRegistered` (perfil de fonte ativado) e o `PolicyChanged` (política de campo, SLA de curadoria ou retenção ativada), com a configuração completa em JSON. A Fase 2.1 acrescenta o `EnrichmentSubmission`, contrato único de entrada de enriquecimento, e os eventos `EnrichmentReceived`, `EnrichmentApplied` e `EnrichmentRejected`. Os nomes de fato ficam em `EventTypes` e os tópicos em `Topics`.

## Quando usar

No produtor que publica um fato e no consumidor que desserializa o mesmo fato. A regra para mudar um campo está em "Evolução dos schemas".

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

No Kafka os eventos vão em Avro. Os schemas ficam em [`Schemas/<evento>/v<n>.avsc`](Schemas/), embutidos no assembly: cada um é o record do evento, com os campos do envelope e o record de dados em `data`. `JsonElement` vai como string com o JSON do valor, então o contrato em C# não muda. `EventSchemas` diz o schema de cada evento e de cada tópico (a união dos records quando o tópico carrega vários eventos), e `AvroEnvelope` converte o envelope para o record Avro e de volta.

A chave de partição é o `InstrumentId`. `im.instrument.events.v1` leva a mudança. `im.instrument.state.v1` leva o registro completo, compactado por chave. Entrega ao menos uma vez: o consumidor deduplica por `EventId`.

```csharp
var updated = new EventEnvelope<InstrumentUpdated>(
    eventId, "instrument.updated", schemaVersion: 1, instrumentId,
    occurredAt, correlationId: batchId, causationId: null,
    new InstrumentUpdated(instrumentId, version, recordedAt, changes));
```

## Evolução dos schemas

**Antes da produção** (até o congelamento da base; ver "Antes da produção" no [`AGENTS.md`](../../AGENTS.md)), cada evento tem só a `v1.avsc`, alterada no lugar. Não crie `v2` nem campo opcional só por compatibilidade: opcional é o campo que pode mesmo faltar. Se a mudança for incompatível com o que o ambiente local já gravou, o registry recusa o schema e a mensagem pede para zerar os volumes; até lá o evento espera na outbox.

**Depois do congelamento**, um schema publicado não muda. Mudança de contrato é um arquivo novo, `v<n+1>.avsc`, ao lado dos anteriores, e o `SchemaVersion` do envelope acompanha.

- **Campo novo é opcional com default:** união com `null` e `"default": null`. Assim o leitor novo lê o que a versão anterior escreveu (compatibilidade backward).
- **Não remova nem renomeie campo, não troque tipo e não acrescente campo obrigatório.** Isso é quebra.
- **Quebra cria o tópico v2** (`im.<domínio>.v2`), com publicação dupla pelo prazo combinado, como diz o [`09-eventos.md`](../../docs/spec/09-eventos.md).

O `SchemaCompatibilityTests` (em `tests/InstrumentManager.Contracts.Tests`) lê todas as versões de cada evento e falha se uma versão nova não lê o que uma anterior escreveu. O Schema Registry repete a verificação (`BACKWARD` por subject) no registro, mas o teste pega a quebra antes do deploy.
