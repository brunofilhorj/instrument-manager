# Eventos

## Convenções

1. **Envelope único** em todos os eventos, com `EventId`, `Type`, `SchemaVersion`, `Subject` (InstrumentId), `OccurredAt`, `CorrelationId` (BatchId) e `CausationId`.
2. **Nomes** no formato domínio.entidade.fato-no-passado. Tópicos no formato `im.<domínio>.v1`.
3. **Chave de partição** é o InstrumentId, o que garante ordem por instrumento. Não há ordem global; consumidores usam `version` para ignorar eventos antigos.
4. **Dois tópicos para o instrumento:** `im.instrument.events.v1` (mudanças, retenção de 14 dias) e `im.instrument.state.v1` (registro completo, compactado por chave) para snapshot e consumidores que entram depois.
5. **Entrega ao menos uma vez** via outbox. Consumidores deduplicam por EventId.
6. **Versionamento:** Schema Registry com compatibilidade backward. Campo novo é opcional. Quebra de contrato cria o tópico v2, com publicação dupla por um prazo combinado. Os schemas Avro ficam em `Contracts/Schemas/<evento>/v<n>.avsc`; o subject é `<tópico>-value` e, num tópico com vários eventos, o schema registrado é a união dos records deles.
7. **Rastreamento.** O produtor põe nos cabeçalhos da mensagem, além de `EventId`, `Type`, `SchemaVersion` e `CorrelationId`, o `traceparent` W3C do span de publicação; o consumidor abre o span dele como filho. Todo span do lote leva o atributo `im.correlation_id`.
8. **Mensagens pequenas.** Payload bruto acima de 1 MB usa claim check: o Connector grava em staging e envia a URI.

## Catálogo

| Evento | Produtor | Tópico e chave | Consumidores | Payload principal |
| --- | --- | --- | --- | --- |
| `raw.received` | Connectors | im.raw.received.v1; SourceId:BatchId | Landing | Envelope bruto, formato, hash |
| `raw.stored` | Landing | im.raw.stored.v1; SourceId:BatchId | Normalizer | URI do objeto, hash, tamanho, formato |
| `ingest.batch-normalized` | Normalizer | im.ingest.v1; SourceId:BatchId | Admin.Api (diário de eventos) | Fonte, lote, formato, candidates gerados, versão do perfil e itens não publicados agrupados por motivo (`ScopeOff`, `MapperOutOfScope`, `Unmapped`, `Quarantined`) e classe, com quantidade e até cinco exemplos |
| `instrument.candidate` | Normalizer | im.instrument.candidate.v1; identificador preferencial | Master | Claims, identificadores, matchScore |
| `dq.conflict-detected` | Master (campo), Normalizer (identidade) | im.dq.v1; InstrumentId | Quality | Caminho, claims em disputa, motivo, `Category` (`Field`, `Identity`, `SourceFreshness`; ausente = `Field`), `Criticality`, `InstrumentKind`, `InstrumentName` |
| `dq.shadow-divergence-detected` | Master | im.dq.v1; InstrumentId | Quality | Caminho, fonte Shadow, valor Active, valor Shadow, outcome que resultaria |
| `dq.resolved` | Quality | im.dq.v1; InstrumentId | Master (campo), Normalizer (identidade) | Caminho, decisão, claim vencedor (vazio quando o curador informa `Value`), quem decidiu, `Category`, `IssueId`, `Value`, `ValidTo`, `TargetInstrumentId` |
| `instrument.created` | Master | im.instrument.events.v1; InstrumentId | Pricing, Enrichers, RelatedProducts, Query | Registro inicial completo |
| `instrument.updated` | Master | im.instrument.events.v1; InstrumentId | Todos | version, changes[] com caminho, valor antigo, novo e outcome |
| `instrument.status-changed` | Master | im.instrument.events.v1; InstrumentId | Todos | De, para, vigência |
| `instrument.state` | Master | im.instrument.state.v1 (compactado); InstrumentId | Distribution, Query | Registro completo e version |
| `corporate-action.applied` | CorporateActions | im.corporate-actions.v1; InstrumentId | Master, Pricing, Enrichers | Tipo, data ex, razão ou valor |
| `price.observed` | Normalizer | im.price.observation.v1 (interno); InstrumentId | Pricing | Observação com fonte, base, modo (Active ou Shadow), AsOf e ReceivedAt |
| `price.updated` | Pricing | im.price.v1; InstrumentId:PriceType | Query, Distribution | Valor, AsOf, ReceivedAt, fonte, defasagem e marcadores de defasado, divergente, hold e derivado (com throttle) |
| `price.suspect-detected` | Pricing | im.dq.v1; InstrumentId | Quality | Observação e motivos |
| `price.divergence-detected` | Pricing | im.dq.v1; InstrumentId | Quality | Tipo, data, observações comparadas, severidade (Soft, Hard), modo |
| `price.level-change-detected` | Pricing | im.dq.v1; InstrumentId | Quality | Tipo, último preço bom, observações do novo patamar |
| `price.eod` | Pricing | im.price.eod.v1; InstrumentId | Enrichers, Query | Fechamento, PU ou cota do dia |
| `facet.analytics.updated` | Enrichers | im.facet.analytics.v1; InstrumentId | Query, Distribution | Faceta, versão, payload, AsOf |
| `facet.related-products.updated` | RelatedProducts | im.facet.related-products.v1 (compactado); InstrumentId | Query, Distribution | Produtos ativos por tipo (sistema, id, papel, estado, resumo de atributos) e version |
| `related-product.received` | Normalizer | im.related-products.received.v1 (interno); System:ProductId | RelatedProducts | Evento ou snapshot com as pernas já resolvidas |
| `source.registered`, `policy.changed` | Admin.Api | im.admin.v1 (compactado); SourceId (perfil de fonte) ou `<Kind>/<Key>` (política) | Connectors, Master, hosts com Registry.Client | Configuração ativada completa e número da versão; `policy.changed` de `FieldPolicySet` dispara recálculo |
| `RelatedProductEvent`, `RelatedProductSnapshot` | Sistemas de origem (entram por qualquer IInstrumentSource) | im.related-products.inbound.v1 (Avro) ou outro transporte com mapeador; System:ProductId | RelatedProducts | Veja o contrato de entrada abaixo |

### Campos de `dq.conflict-detected` e `dq.resolved`

Os dois eventos ganharam campos opcionais no schema `v2` (união com `null` e default `null`). Quem já gravou a `v1` continua legível. O `dq.conflict-detected` `v3` acrescenta `InstrumentName`, opcional: o Master grava o nome do instrumento e o Normalizer o nome do item em quarentena, e a Quality o guarda na issue para a fila de curadoria.

O Master grava `Category = Field`, a criticidade da política do caminho e a classe do instrumento. Caminho cuja classe não está na política sai com `Criticality` ausente. O Normalizer grava `Category = Identity`.

Conflito de identidade: `Path` é `identity` (não é caminho de campo). `Claims` lista os instrumentos em disputa — `claimId` e o valor JSON são o `instrument_id`, `sourceId` é a fonte. A chave é o primeiro instrumento dessa lista. Quarentena sem instrumento (mapeamento que não chegou a uma linha) usa o id da quarentena como chave. `InstrumentKind` vem do pedido de resolução quando ele existe.

`Value` em `dq.resolved` é o JSON informado pelo curador quando não escolhe um claim; nesse caso `WinningClaimId` vai vazio. `ValidTo` é a data de calendário em que o override expira. `TargetInstrumentId` é o instrumento escolhido numa decisão de identidade.

A quarentena grava o evento na `normalizer_outbox`, na mesma transação da linha de quarentena. Os hosts compartilham o banco, mas não a tabela `outbox` do Master: a migração dele cria essa tabela sem `IF NOT EXISTS`. O Normalizer drena a própria outbox para o tópico de cada tipo (`im.dq.v1` ou `im.ingest.v1`). Sem Kafka (candidate fora do Kafka), o dreno vai para o log.

### Resumo do lote (`ingest.batch-normalized`)

Um evento por lote, gravado na `normalizer_outbox` na mesma transação que marca o lote em `normalizer_processed`, e só no primeiro processamento: lote que volta pela retentativa não repete o resumo. O `Subject` é `SourceId:BatchId`. `Reason` é texto, não enum Avro, para que um motivo novo não quebre quem lê o schema antigo. Os exemplos são o identificador preferencial do item (`TICKER:…`, `CETIP_CODE:…`) quando o mapeamento chegou a ele, ou o motivo do mapeador quando não chegou. `ProfileVersion` é a versão do perfil da fonte em uso e fica ausente quando o host usa o padrão do código. O Admin.Api grava o evento no diário que alimenta a tela Eventos (decisão 25 do design da Fase 1).

## Contratos em C#

```
public sealed record EventEnvelope<T>(
    string EventId, string Type, int SchemaVersion, string Subject,
    DateTimeOffset OccurredAt, string? CorrelationId, string? CausationId, T Data);

public sealed record InstrumentUpdated(
    string InstrumentId, long Version, DateTimeOffset RecordedAt,
    IReadOnlyList<FieldChange> Changes);

public sealed record FieldChange(
    string Path, JsonElement? Old, JsonElement? New,
    ResolutionOutcome Outcome, string WinningSourceId);

public sealed record PriceUpdated(
    string InstrumentId, PriceType PriceType, decimal Value, string Currency,
    DateTimeOffset AsOf, DateTimeOffset ReceivedAt, string SourceId, int DelaySeconds);

// Contrato de entrada genérico para produtos relacionados (substitui o StrategyEvent; Fase 2)
public sealed record RelatedProductEvent(
    string System, string ProductType, string ProductId, RelatedProductState State,
    IReadOnlyList<RelatedProductLeg> Legs, JsonElement? Attributes, string? AttributesSection,
    DateTimeOffset OccurredAt);
public sealed record RelatedProductLeg(IdentifierRef Instrument, string Role);
public sealed record RelatedProductSnapshot(
    string System, string ProductType, IReadOnlyList<RelatedProductEvent> Open, DateTimeOffset AsOf);
```

Os eventos de produto relacionado (operação estruturada, BTC, termo) podem chegar por Kafka, fila, REST, arquivo ou banco. O mapeador do respectivo transporte os traduz para `RelatedProductEvent`, e o RelatedProducts só conhece esse contrato. O snapshot fecha os produtos do sistema e tipo que não aparecem nele.

## Garantias para o consumidor

1. Mudanças de um mesmo instrumento chegam em ordem; entre instrumentos, não.
2. Eventos podem se repetir. Trate pelo EventId ou pela version.
3. Quem precisa do estado completo lê o tópico state ou a Query API. Os eventos de mudança servem para reagir.
4. A Query API devolve a version e o asOf, para comparar com o que o consumidor já viu.
