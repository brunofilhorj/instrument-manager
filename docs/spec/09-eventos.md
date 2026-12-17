# Eventos

## Convenções

1. **Envelope único** em todos os eventos, com `EventId`, `Type`, `SchemaVersion`, `Subject` (InstrumentId), `OccurredAt`, `CorrelationId` (BatchId) e `CausationId`.
2. **Nomes** no formato domínio.entidade.fato-no-passado. Tópicos no formato `im.<domínio>.v1`.
3. **Chave de partição** é o InstrumentId, o que garante ordem por instrumento. Não há ordem global; consumidores usam `version` para ignorar eventos antigos.
4. **Dois tópicos para o instrumento:** `im.instrument.events.v1` (mudanças, retenção de 14 dias) e `im.instrument.state.v1` (registro completo, compactado por chave) para snapshot e consumidores que entram depois.
5. **Entrega ao menos uma vez** via outbox. Consumidores deduplicam por EventId.
6. **Versionamento:** Schema Registry com compatibilidade backward. Campo novo é opcional. Quebra de contrato cria o tópico v2, com publicação dupla por um prazo combinado. Os schemas Avro ficam em `Contracts/Schemas/<evento>/v<n>.avsc`; o subject é `<tópico>-value` e, num tópico com vários eventos, o schema registrado é a união dos records deles.
7. **Mensagens pequenas.** Payload bruto acima de 1 MB usa claim check: o Connector grava em staging e envia a URI.

## Catálogo

| Evento | Produtor | Tópico e chave | Consumidores | Payload principal |
| --- | --- | --- | --- | --- |
| `raw.received` | Connectors | im.raw.received.v1; SourceId:BatchId | Landing | Envelope bruto, formato, hash |
| `raw.stored` | Landing | im.raw.stored.v1; SourceId:BatchId | Normalizer | URI do objeto, hash, tamanho, formato |
| `instrument.candidate` | Normalizer | im.instrument.candidate.v1; identificador preferencial | Master | Claims, identificadores, matchScore |
| `dq.conflict-detected` | Master (campo), Normalizer (identidade) | im.dq.v1; InstrumentId | Quality | Caminho, claims em disputa, motivo |
| `dq.shadow-divergence-detected` | Master | im.dq.v1; InstrumentId | Quality | Caminho, fonte Shadow, valor Active, valor Shadow, outcome que resultaria |
| `dq.resolved` | Quality | im.dq.v1; InstrumentId | Master (campo), Normalizer (identidade) | Caminho, decisão, claim vencedor, quem decidiu |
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
