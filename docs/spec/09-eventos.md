# Eventos

## Convenções

1. **Envelope único** em todos os eventos, com `EventId`, `Type`, `SchemaVersion`, `Subject` (InstrumentId), `OccurredAt`, `CorrelationId` (BatchId) e `CausationId`.
2. **Nomes** no formato domínio.entidade.fato-no-passado. Tópicos no formato `im.<domínio>.v1`.
3. **Chave de partição** é o InstrumentId, o que garante ordem por instrumento. Não há ordem global; consumidores usam `version` para ignorar eventos antigos.
4. **Dois tópicos para o instrumento:** `im.instrument.events.v1` (mudanças, retenção de 14 dias) e `im.instrument.state.v1` (registro completo, compactado por chave) para snapshot e consumidores que entram depois.
5. **Entrega ao menos uma vez** via outbox. Consumidores deduplicam por EventId.
6. **Versionamento:** antes da produção (até o congelamento da base), cada evento tem só a `v1`, alterada no lugar; mudança incompatível exige zerar os volumes do compose. Depois do congelamento, Schema Registry com compatibilidade backward: campo novo é opcional e quebra de contrato cria o tópico v2, com publicação dupla por um prazo combinado. Os schemas Avro ficam em `Contracts/Schemas/<evento>/v<n>.avsc`; o subject é `<tópico>-value` e, num tópico com vários eventos, o schema registrado é a união dos records deles.
7. **Rastreamento.** O produtor põe nos cabeçalhos da mensagem, além de `EventId`, `Type`, `SchemaVersion` e `CorrelationId`, o `traceparent` W3C do span de publicação; o consumidor abre o span dele como filho. Todo span do lote leva o atributo `im.correlation_id`.
8. **Mensagens pequenas.** Payload bruto acima de 1 MB usa claim check: o Connector grava em staging e envia a URI.

## Catálogo

| Evento | Produtor | Tópico e chave | Consumidores | Payload principal |
| --- | --- | --- | --- | --- |
| `raw.received` | Connectors | im.raw.received.v1; SourceId:BatchId | Landing | Envelope bruto, formato, hash |
| `raw.stored` | Landing | im.raw.stored.v1; SourceId:BatchId | Normalizer | URI do objeto, hash, tamanho, formato |
| `ingest.batch-normalized` | Normalizer | im.ingest.v1; SourceId:BatchId | Admin.Api (diário de eventos) | Fonte, lote, formato, candidates e itens de enriquecimento gerados, versão do perfil e itens não publicados agrupados por motivo (`ScopeOff`, `MapperOutOfScope`, `Unmapped`, `Quarantined`, `UnregisteredType`, `PendingReference`, `SupersededLine`) e classe, com quantidade e até cinco exemplos |
| `instrument.candidate` | Normalizer | im.instrument.candidate.v1; identificador preferencial | Master | Claims, identificadores, matchScore |
| `dq.conflict-detected` | Master (campo), Normalizer (identidade e referência pendente), Enrichment (aprovação) | im.dq.v1; InstrumentId | Quality | Caminho, claims em disputa, motivo, `Category` (`Field`, `Identity`, `SourceFreshness`, `EnrichmentApproval`, `PendingReference`), `Criticality`, `InstrumentKind`, `InstrumentName`, `EnrichmentItemId`, `CanCreateInstrument`, `Incoming`, `QuarantineId` |
| `dq.shadow-divergence-detected` | Master | im.dq.v1; InstrumentId | Quality | Caminho, fonte Shadow, valor Active, valor Shadow, outcome que resultaria |
| `dq.conflict-cleared` | Quem abriu o conflito (Normalizer, Enrichment) | im.dq.v1; InstrumentId | Quality | Caminho, `Category` e motivo. Encerra a issue aberta, com ator `system` |
| `dq.resolved` | Quality | im.dq.v1; InstrumentId | Master (campo), Normalizer (identidade), Enrichment (aprovação) | Caminho, decisão, claim vencedor (vazio quando o curador informa `Value`), quem decidiu, `Category`, `IssueId`, `Value`, `ValidTo`, `TargetInstrumentId`, `EnrichmentItemId`, `Reason`, `QuarantineId` |
| `instrument.created` | Master | im.instrument.events.v1; InstrumentId | Enrichment, Enrichers, Query | Registro inicial completo |
| `instrument.updated` | Master | im.instrument.events.v1; InstrumentId | Todos | version, changes[] com caminho, valor antigo, novo e outcome |
| `instrument.status-changed` | Master | im.instrument.events.v1; InstrumentId | Todos | De, para, vigência |
| `instrument.state` | Master | im.instrument.state.v1 (compactado); InstrumentId | DataLake, Distribution, Query, Enrichment (classe e moeda, Fase 2.2) | Registro completo e version |
| `corporate-action.applied` | CorporateActions | im.corporate-actions.v1; InstrumentId | Master, Pricing, Enrichers | Tipo, data ex, razão ou valor |
| `price.updated` | Enrichment (biblioteca Pricing) | im.price.v1; InstrumentId:PriceType:PriceUnit | Query, DataLake, Distribution | Valor, moeda, unidade, base, AsOf, fonte e marca de divergente; só quando algo disso muda |
| `facet.analytics.updated` | Enrichers | im.facet.analytics.v1; InstrumentId | Query, DataLake, Distribution | Faceta, versão, payload, AsOf |
| `enrichment.submitted` | Qualquer fonte | im.enrichment.inbound.v1 (entrada) ou outro transporte com mapeador; SourceId:Type:ItemKey | Landing | `EnrichmentSubmission`, o contrato único de enriquecimento (ver `05-contrato-net.md`) |
| `enrichment.received` | Normalizer | im.enrichment.received.v1 (interno); SourceId:Type:ItemKey | Enrichment | Item com as referências resolvidas e o modo da fonte |
| `enrichment.applied`, `enrichment.rejected` | Enrichment | im.enrichment.events.v1; SourceId:Type:ItemKey | DataLake, Distribution, Admin.Api (diário) | Tipo, instrumentos, versão, motivos e quem decidiu |
| `related-product.changed`, `product-offering.changed` | Enrichment (biblioteca RelatedProducts) | im.related-products.v1 (compactado); `product:<id>` ou `offering:<id>` | Query, DataLake, Distribution | Registro completo e version |
| `source.registered`, `policy.changed` | Admin.Api | im.admin.v1 (compactado); SourceId (perfil de fonte) ou `<Kind>/<Key>` (política) | Connectors, Master, hosts com Registry.Client | Configuração ativada completa e número da versão; `policy.changed` de `FieldPolicySet` dispara recálculo |

### Campos de `dq.conflict-detected` e `dq.resolved`

`Category` é obrigatória nos dois (Fase 2.0). `InstrumentName` é opcional: o Master e o Normalizer gravam o nome do instrumento (na quarentena sem instrumento, o nome do item recebido), e a Quality o guarda na issue para a fila de curadoria.

`EnrichmentItemId` acompanha `EnrichmentApproval`: no conflito, é o item em aprovação; na decisão, o item que o curador viu.

Item em aprovação: `InstrumentId` é a chave do item (`SourceId:Type:ItemKey`) e `Path` é o tipo. `Claims` traz primeiro o item em aprovação e, se houver, o conteúdo em vigor. O `claimId` é o id do item e o valor é `{ operation, instrumentIds, payload }`, para a curadoria ver também a troca de instrumento e a retirada. `InstrumentKind` só vai quando o item é de uma classe só. A decisão é `Approve` ou `Decline`; `Decline` exige `Reason`, que chega à fonte nos motivos do `enrichment.rejected`. Aprovação que perde o sentido antes da decisão sai por `dq.conflict-cleared`.

O Master grava `Category = Field`, a criticidade da política do caminho e a classe do instrumento. Caminho cuja classe não está na política sai com `Criticality` ausente. O Normalizer grava `Category = Identity`.

Referência pendente: `InstrumentId` é a chave do item (`SourceId:Type:ItemKey`), `Path` é `pendingReference` e `Claims` lista os identificadores que não acharam instrumento. A criticidade é a do tipo de enriquecimento; candidate sai sem ela.

Conflito de identidade: `Path` é `identity` (não é caminho de campo). `Claims` lista os instrumentos em disputa: `claimId` é o `instrument_id`, `sourceId` é a fonte e o valor é o retrato do instrumento. `Incoming` é o que a fonte mandou, no mesmo formato (`IdentityParty`: `{ name, kind, market, segment, currentLineId, identifiers: [{ type, value }] }`), para o curador comparar os dois lados. O retrato é o que o Normalizer conhece no momento do conflito: nome e mercado da criação do instrumento, e os códigos vigentes, sem os de escopo de outra fonte. `Incoming` fica ausente quando o mapeamento não chegou a uma linha. A chave é o primeiro instrumento dessa lista. Quarentena sem instrumento (mapeamento que não chegou a uma linha) usa o id da quarentena como chave. `InstrumentKind` vem do pedido de resolução quando ele existe.

`QuarantineId` acompanha `Identity`: no conflito, é a linha em quarentena; na decisão e no descarte, a linha que o curador viu.

- **Uma issue por instrumento.** Quando outra linha conflita com o mesmo instrumento, a issue passa a mostrar a mais recente. Decidir ou descartar com o id da anterior é recusado com 409 (`issue.item-replaced`), e a tela pede nova conferência.
- **A decisão vale só para aquela linha.** O Normalizer aplica exatamente a quarentena indicada, mesmo que outra tenha chegado depois. As outras do instrumento continuam abertas, sem issue própria, e voltam à fila quando a fonte reenviar a linha. Se a fonte não reenviar, não voltam.
- **Reenvio da mesma linha.** Com a mesma fonte, motivo, instrumentos e identificadores, a quarentena aberta é reaproveitada e o conflito sai de novo com o mesmo `QuarantineId`, então o reenvio não invalida o que o curador está vendo. Mapeamento que não chegou a uma linha não tem identificadores para comparar e abre sempre outra.
- **Reenvio antes de a decisão ser aplicada.** A issue pode reabrir numa quarentena que a decisão anterior fecha em seguida. A nova decisão é aplicada assim mesmo: vale a última.

`Value` em `dq.resolved` é o JSON informado pelo curador quando não escolhe um claim; nesse caso `WinningClaimId` vai vazio. `ValidTo` é a data de calendário em que o override expira. `TargetInstrumentId` é o instrumento escolhido numa decisão de identidade (`AssignInstrument`). Com `CanCreateInstrument` no conflito, o curador também pode decidir `CreateInstrument`, sem alvo: a linha é outro instrumento, e o próximo lote da fonte o cria (`03-identidade.md`, ajuste 13).

A quarentena grava o evento na `normalizer_outbox`, na mesma transação da linha de quarentena. Os hosts compartilham o banco, mas não a tabela `outbox` do Master: a migração dele cria essa tabela sem `IF NOT EXISTS`. O Normalizer drena a própria outbox para o tópico de cada tipo (`im.dq.v1` ou `im.ingest.v1`). Sem Kafka (candidate fora do Kafka), o dreno vai para o log.

### Resumo do lote (`ingest.batch-normalized`)

Um evento por lote, gravado na `normalizer_outbox` na mesma transação que marca o lote em `normalizer_processed`, e só no primeiro processamento: lote que volta pela retentativa não repete o resumo. O `Subject` é `SourceId:BatchId`. `Reason` é texto, não enum Avro, para que um motivo novo não quebre quem lê o schema antigo. Os exemplos são o identificador preferencial do item (`TICKER:…`, `CETIP_CODE:…`) quando o mapeamento chegou a ele, ou o motivo do mapeador quando não chegou. Item recusado por dado inválido entra como `Unmapped`, com o identificador seguido do erro. Lote que falha não gera resumo enquanto não for normalizado: fica em `normalizer_attempt`, repete com espera crescente e, esgotadas as tentativas, vai para quarentena. `ProfileVersion` é a versão do perfil da fonte em uso e fica ausente quando o host usa o padrão do código. O Admin.Api grava o evento no diário que alimenta a tela Eventos (decisão 25 do design da Fase 1).

## Tópicos do Data Lake

Proposta para a Fase 5, a fechar com o time do Lake. O host DataLake consome os tópicos internos e publica em tópicos próprios. O Lake não lê tópico interno, e os internos podem mudar sem afetá-lo.

| Tópico | Escopo | Chave |
| --- | --- | --- |
| `im.datalake.instrument.v1` | Cadastro consolidado | InstrumentId |
| `im.datalake.price.v1` | Preço vigente | InstrumentId:PriceType:PriceUnit |
| `im.datalake.product.v1` | Produtos relacionados e ofertas | `product:<id>` ou `offering:<id>` |
| `im.datalake.enrichment.v1` | Demais enriquecimentos | SourceId:Type:ItemKey |
| `im.datalake.restricted.v1` | Tudo que vier de tipo com acesso restrito, seja preço, produto ou outro | A do escopo de origem |

1. **O acesso é por tópico.** O consumidor recebe leitura só dos escopos liberados. Dado restrito nunca sai nos outros tópicos.
2. **Dentro do escopo, filtro.** Classe, tipo e fonte vão nos cabeçalhos da mensagem; não há tópico por classe, tipo ou campanha.
3. **Composição.** Toda mensagem ligada a instrumento leva um resumo dele, para uso direto. O cruzamento entre escopos é feito no Lake, pelo `instrumentId`. O resumo é o do momento da publicação; o vigente está em `im.datalake.instrument.v1`.
4. **Estado, não mudança.** Cada mensagem traz o conteúdo completo e a `version`, em tópico compactado. O histórico fica no Lake.
5. **Retirada.** `operation` `Close` avisa que o dado deixou de valer.
6. **Restrição que muda.** Quando um tipo passa a ser restrito, o host publica `Close` no tópico de origem e o conteúdo no restrito. O que o Lake já gravou é responsabilidade dele.

O host não lê o banco de outro host. O `enrichment.applied` ainda não leva o conteúdo do item, então a Fase 5 precisa de um evento interno que o leve. Defina-o antes do congelamento da base.

Cadastro (valores ilustrativos):

```json
{
  "eventId": "…",
  "type": "datalake.instrument",
  "schemaVersion": 1,
  "subject": "<instrument_id>",
  "occurredAt": "2026-12-26T13:00:00Z",
  "data": {
    "instrumentId": "<instrument_id>",
    "version": 7,
    "operation": "Upsert",
    "kind": "Equity",
    "status": "Active",
    "identifiers": [
      { "type": "TICKER", "value": "PETR4" },
      { "type": "ISIN", "value": "BRPETRACNPR6" }
    ],
    "fields": [
      { "path": "currency", "value": "\"BRL\"" }
    ],
    "heldFields": []
  }
}
```

Enriquecimento (o `restricted` usa o mesmo formato; `scope` diz a origem):

```json
{
  "eventId": "…",
  "type": "datalake.enrichment",
  "schemaVersion": 1,
  "subject": "partner-demo:analystNote:N-1",
  "occurredAt": "2026-12-26T13:00:00Z",
  "data": {
    "scope": "enrichment",
    "enrichmentType": "analystNote",
    "contentVersion": 1,
    "sourceId": "partner-demo",
    "itemKey": "N-1",
    "version": 3,
    "operation": "Upsert",
    "observedAt": "2026-12-22T13:00:00Z",
    "instruments": [
      { "instrumentId": "<instrument_id>", "kind": "Equity", "ticker": "ENBR3F", "isin": "BRENBRACNOR2" }
    ],
    "payload": "{\"rating\":\"Buy\",\"targetPrice\":24.5}"
  }
}
```

`value` e `payload` são JSON em texto, como nos eventos internos: o Avro fica estável quando entra um campo ou tipo novo.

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
    string InstrumentId, PriceType PriceType, decimal Value, PriceUnit Unit, string Currency,
    PriceBasis Basis, DateTimeOffset AsOf, DateTimeOffset ReceivedAt, string SourceId, bool Divergent);
```

Eventos de enriquecimento, preço e produto entram nas fases 2.1, 2.2 e 2.3. A aprovação usa `dq.conflict-detected` e `dq.resolved` com `Category = EnrichmentApproval`, e a pendência vencida usa `PendingReference`. A divergência de preço usa `PriceDivergence`, com `Path` `pricing.<tipo>.<unidade>`, e `dq.conflict-cleared` também avisa a Quality que as fontes voltaram a concordar.

## Garantias para o consumidor

1. Mudanças de um mesmo instrumento chegam em ordem; entre instrumentos, não.
2. Eventos podem se repetir. Trate pelo EventId ou pela version.
3. Quem precisa do estado completo lê o tópico state ou a Query API. Os eventos de mudança servem para reagir.
4. A Query API devolve a version e o asOf, para comparar com o que o consumidor já viu.
