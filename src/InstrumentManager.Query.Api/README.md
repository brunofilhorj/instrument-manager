# InstrumentManager.Query.Api

API de leitura do instrumento consolidado. Atualiza um modelo próprio a partir de `instrument.*` e das facetas. A resposta traz `version` e `asOf`.

O desenho está em [`docs/spec/01-servicos.md`](../../docs/spec/01-servicos.md). Busca por texto e por identificador usa o read model. Não é o banco do Master.

## Quando usar

Para consultar por `instrument_id` ou por alias (ticker, ISIN, código CETIP, CNPJ). `include` pede faceta. Toda chamada leva JWT com audiência `internal` e papel `reader`. Sem credencial é `401`; parceiro ou papel insuficiente é `403`. No ambiente `Local`, o token sai de `POST /local/token`.

## Quando não usar

Não grave claim, não rode survivorship e não exponha tópico interno. Parceiro não vê estratégia nem campo interno, a menos que a política libere.

## Componentes

Minimal API sobre `InstrumentReadStore`, que lê só `instrument_read`, `instrument_read_field` e `instrument_read_alias`. O Master grava essas tabelas na mesma transação do outbox. A connection string é `ConnectionStrings:Query`.

| Rota | Parâmetros | Resposta |
| --- | --- | --- |
| `GET /instruments/{instrumentId}` | `asOf` opcional (`yyyy-MM-dd`) | `200` com o instrumento, `404` se não existe ou não existia em `asOf`, `406` para `Accept` não servido |
| `GET /instruments/by-alias` | `idType` (nome de `IdentifierType`), `idValue`, `asOf` opcional | `200` com `instruments` e `isAmbiguous`, `400` (ProblemDetails) para parâmetro inválido, `404` sem resultado, `406` para `Accept` não servido |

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

### Formato de `fields`

O header `Accept` escolhe o formato. A resposta sempre traz `Vary: Accept`.

| `Accept` | `fields` |
| --- | --- |
| ausente, `application/json`, `application/*` ou `*/*` | JSON aninhado por segmento do caminho (padrão), como no exemplo acima |
| `application/vnd.instrument-manager.flat+json` | Uma chave por caminho canônico: `{ "fixedIncome.indexer": "CDI", "fixedIncome.indexPercent": 110 }` |
| qualquer outro | `406 Not Acceptable` |

Com mais de um tipo aceito vence o de maior `q`; no empate, o primeiro da lista. `heldFields` traz os caminhos nos dois formatos: é referência ao campo, não valor. Um valor objeto é folha e não se mistura com caminhos mais longos; o modelo canônico não tem caminho que seja valor e prefixo de outro (`InoaClaimPathTests` segura isso nos mapeadores).
