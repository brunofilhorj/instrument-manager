# InstrumentManager.Query.Api

Módulo da aplicação [`api`](../InstrumentManager.Api/README.md). As chaves `Query:*` abaixo valem com o módulo sozinho; na aplicação, as comuns vêm de `Shared:*`.

API de leitura do instrumento consolidado. Atualiza um modelo próprio a partir de `instrument.*` e das facetas. A resposta traz `version` e `asOf`.

O desenho está em [`docs/spec/01-servicos.md`](../../docs/spec/01-servicos.md). Busca por texto e por identificador usa o read model. Não é o banco do Master.

## Quando usar

Para consultar por `instrument_id` ou por alias (ticker, ISIN, código CETIP, CNPJ). `include` pede faceta. Toda chamada leva JWT com audiência `internal` e um dos papéis internos. Sem credencial é `401`; parceiro ou papel insuficiente é `403`. No ambiente `Local`, o token sai de `POST /local/token`.

## Quando não usar

Não grave claim, não rode survivorship e não exponha tópico interno. Parceiro não vê estratégia nem campo interno, a menos que a política libere.

## Componentes

Minimal API sobre `InstrumentSummaryStore` (listagem) e `InstrumentReadStore` (registro completo), que leem só `instrument_read`, `instrument_read_field` e `instrument_read_alias`, e sobre `EnrichmentReadStore`, que lê a `enrichment_read` do Enrichment. O Master grava as três primeiras na mesma transação do outbox. A connection string é `ConnectionStrings:Query`.

| Rota | Parâmetros | Resposta |
| --- | --- | --- |
| `GET /instruments` | filtros, `limit` e `cursor`, todos opcionais | `200` com `items` (resumo) e `nextCursor`, `400` para parâmetro inválido |
| `GET /instruments/{instrumentId}` | `asOf` opcional (`yyyy-MM-dd`), `include` opcional | `200` com o instrumento, `400` para `include` inválido, `404` se não existe ou não existia em `asOf`, `406` para `Accept` não servido |
| `GET /instruments/by-alias` | `idType` (nome de `IdentifierType`), `idValue`, `asOf` e `include` opcionais | `200` com `instruments` e `isAmbiguous`, `400` (ProblemDetails) para parâmetro inválido, `404` sem resultado, `406` para `Accept` não servido |

`idValue` é normalizado (sem espaços, caixa alta). O ISIN identifica o papel: por ele, ENBR3 e ENBR3F voltam juntos com `isAmbiguous: true`.

```json
{
  "instrumentId": "0190f0c0-7c3a-7c2a-8a11-6a2f0e5b9d10",
  "kind": "CDB",
  "status": "Active",
  "version": 1,
  "asOf": null,
  "isPending": false,
  "heldFields": ["fixedIncome.indexPercent"],
  "fields": { "fixedIncome": { "indexer": "CDI", "indexPercent": 110 } },
  "aliases": [{ "idType": "CETIP_CODE", "idValue": "CDBR260086U", "sourceSystem": "inoa" }]
}
```

- `version` conta as versões publicadas (`instrument.created` + `instrument.updated`). É sempre a atual, mesmo com `asOf`.
- `isPending` marca instrumento novo com conflito crítico, ainda não publicado (`version` 0).
- `heldFields` lista os caminhos cujo valor está segurado por divergência.
- Com `asOf`, `fields` e `aliases` trazem o que valia no mercado naquela data (`ValidFrom/To`). Sem `asOf`, a visão vigente.

### Listagem resumida

`GET /instruments?kind=CDB&indexer=CDI&maturityTo=2027-12-31` devolve só o necessário para reconhecer cada instrumento. O registro completo está em `href`.

```json
{
  "items": [
    {
      "instrumentId": "0190f0c0-7c3a-7c2a-8a11-6a2f0e5b9d10",
      "name": "CDBR260086U",
      "kind": "CDB",
      "status": "Active",
      "version": 1,
      "aliases": [{ "idType": "CETIP_CODE", "idValue": "CDBR260086U", "sourceSystem": "inoa" }],
      "issuerCnpj": "05000005000138",
      "issuerName": "RIOBM",
      "indexer": "CDI",
      "maturityDate": "2027-01-29",
      "href": "/instruments/0190f0c0-7c3a-7c2a-8a11-6a2f0e5b9d10"
    }
  ],
  "nextCursor": null
}
```

- `q` busca um trecho do nome, do emissor ou de um identificador vigente, ou o `instrument_id` inteiro.
- Filtros, combinados com E: `kind`, `status`, `issuerCnpj` (com ou sem pontuação), `indexer`, `maturityFrom` e `maturityTo` (inclusivos). Sem `status`, Pending fica fora.
- `limit` vai de 1 a 100; o padrão é 10. Para a próxima página, repita os filtros e envie o `nextCursor` recebido no parâmetro `cursor` (`&cursor=<nextCursor>`).
- Parâmetro desconhecido devolve `400` com o nome dele. Só há a visão vigente, então `asOf` e `include` também são recusados aqui.
- `version` igual não garante registro idêntico: `heldFields` e enriquecimentos mudam sem alterá-la.
- Para carga completa, leia o tópico `im.instrument.state.v1`.

### Enriquecimento com `include`

`include=<tipo>[,<tipo>]` acrescenta `enrichments`, com uma lista por tipo. Há um item por fonte e chave, porque várias fontes do mesmo tipo convivem.

```json
"enrichments": {
  "analystNote": [
    { "sourceId": "parceiro", "itemKey": "N-1", "observedAt": "2026-12-01T10:00:00+00:00", "version": 2, "schemaVersion": 1, "payload": { "rating": "Buy" } }
  ]
}
```

- `include=*` traz todos os tipos que a audiência pode ler, menos os de destino `Claims`. Não combina com nomes.
- Tipo autorizado sem conteúdo vem com a lista vazia. Tipo que a audiência não pode ler (`Audiences` do tipo no Registry) não vem.
- `400` para tipo não registrado, para tipo de destino `Claims` (o conteúdo já sai em `fields`) e para `include` com `asOf`, porque só há a visão atual.
- Sem `include`, a resposta não muda.

Os tipos vêm de `Query:Registry` (sem ele, os do código). Com `Query:Kafka:Enabled`, tipo novo ou alterado vale sem reiniciar.

### Formato de `fields`

O header `Accept` escolhe o formato. A resposta sempre traz `Vary: Accept`.

| `Accept` | `fields` |
| --- | --- |
| ausente, `application/json`, `application/*` ou `*/*` | JSON aninhado por segmento do caminho (padrão), como no exemplo acima |
| `application/vnd.instrument-manager.flat+json` | Uma chave por caminho canônico: `{ "fixedIncome.indexer": "CDI", "fixedIncome.indexPercent": 110 }` |
| qualquer outro | `406 Not Acceptable` |

Com mais de um tipo aceito vence o de maior `q`; no empate, o primeiro da lista. `heldFields` traz os caminhos nos dois formatos: é referência ao campo, não valor. Um valor objeto é folha e não se mistura com caminhos mais longos; o modelo canônico não tem caminho que seja valor e prefixo de outro (`InoaClaimPathTests` segura isso nos mapeadores).
