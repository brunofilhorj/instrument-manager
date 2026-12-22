# Design — Fase 2.3

Fonte de verdade: `docs/spec/02-modelo.md` (Produtos relacionados), `08-preco-e-fontes.md` e o design da 2.1. Aqui só o que é específico de produto.

## Decisões

1. **Dois tipos na esteira.** `relatedProducts` (`Links`) leva a operação com os componentes; `productOfferings` (`State`) leva a oferta. Separados porque têm ritmo, aprovação e audiência diferentes. Os handlers ficam na biblioteca `InstrumentManager.RelatedProducts`, carregada pelo host Enrichment.
2. **Definição no Registry.** Tipo `ProductDefinition`, chave = código, com aprovação por duas pessoas. O conteúdo traz `TermsSchema`, `ComponentRoles[]` (`Role`, `Min`, `Max`, `RequiresInstrument`, `TermsSchema`) e `ConditionsSchema`. O produto guarda a versão com que foi validado; versão nova não revalida o que já existe.
3. **Estrutura não é definição.** Call Spread, Collar ou Booster são o campo `structure` de um produto `FlexibleOption`. Assim uma estratégia nova não exige definição.
4. **Conteúdo do produto:**

   ```json
   {
     "definition": "FlexibleOption", "structure": "CallSpread",
     "name": "Call Spread PETR4 30/35", "state": "Active",
     "startDate": "2026-12-22", "maturityDate": "2027-06-30", "terms": {},
     "instrumentRef": null,
     "components": [
       { "sequence": 1, "role": "Option", "ref": "u1", "side": "Buy",  "ratio": 1, "terms": { "optionType": "Call", "strike": 30.00 } },
       { "sequence": 2, "role": "Option", "ref": "u1", "side": "Sell", "ratio": 1, "terms": { "optionType": "Call", "strike": 35.00 } }
     ]
   }
   ```

   `ref` aponta para o `RefId` do envelope (2.1, decisão 7). O item é sempre o produto completo, não uma diferença.
5. **Conteúdo da oferta:**

   ```json
   {
     "productKey": "CS-PETR4-0001", "state": "Open",
     "price": { "value": 1.25, "currency": "BRL", "unit": "PerUnit" }, "rate": null,
     "minQuantity": 100, "maxQuantity": null, "quantityStep": 100,
     "minInvestment": null, "availableQuantity": 50000,
     "distributionStart": "2026-12-22T10:00:00-03:00", "distributionEnd": "2027-01-15T17:00:00-03:00",
     "settlementDate": "2027-01-18", "conditions": {}, "documentUrl": null
   }
   ```

   `rate` é `{ value, kind }`, com `kind` definido no schema de condições da definição (no BTC, taxa anual do doador ou do tomador). Intervalo de distribuição fechado no início e aberto no fim. `documentUrl` só `https`, guardado como texto e nunca acessado pelo servidor.
6. **Identidade do produto.** `product_id` é UUID v7 nosso; a origem é (`SourceId`, `ItemKey`), única. O mesmo produto em duas fontes são duas linhas: não há fusão nesta fase. `productKey` da oferta é resolvido dentro da mesma fonte.
7. **Dependência pendente.** O handler pode devolver `Missing(tipo, chave)`. O item fica `PendingDependency` e é reavaliado quando a dependência é aplicada, com o mesmo prazo das referências. É capacidade da esteira, disponível a qualquer tipo.
8. **Referência opcional.** O mapeador marca `Required` conforme a origem, e o handler confere com `RequiresInstrument` da definição. Componente sem instrumento guarda os identificadores; quando resolver, a republicação da 2.1 (decisão 19) atualiza só a ligação, sem nova aprovação, porque o conteúdo é o mesmo.
9. **Fechamento.** `state` `Closed` ou `Cancelled` no produto, `Closed` ou `Suspended` na oferta, e a operação `Close` seguem `CloseApproval`. Para isso valer, o restante do conteúdo precisa ser igual ao aplicado; se mudou outra coisa, segue a aprovação normal. Produto fechado torna as ofertas indisponíveis, sem alterá-las. Reabrir exige aprovação.
10. **Vencimento** não muda o estado: a leitura marca `matured` quando `maturityDate` passou, e o produto sai dos ativos.
11. **Persistência.** `related_product`, `product_component`, `product_offering` e histórico por versão (`related_product_version`, `product_offering_version`), com `ObservedAt` e `RecordedAt`. Índice por instrumento em `product_component`.
12. **Dados de cliente.** Os schemas da semente usam `additionalProperties: false`, inclusive nos objetos internos, e o Admin.Api recusa `ProductDefinition` cujos schemas não façam o mesmo. Isso barra campo não previsto, não texto livre; a revisão no `Manual` cobre o resto.
13. **Eventos.** Tópico `im.related-products.v1` compactado, chaves `product:<id>` e `offering:<id>`, com o registro completo e a versão.
14. **BTC.** A oferta de aluguel da corretora é `Product` `SecuritiesLending` com `ProductOffering`. Os arquivos da B3 (posição em aberto e empréstimos registrados) são estatística do ativo: não têm operação nem oferta. Entram, se houver interesse, como tipo próprio, com direitos de uso confirmados e sem coleta automatizada.

## Semente das definições

| Definição | Papéis | Termos principais |
| --- | --- | --- |
| `SecuritiesLending` | `Underlying` (1) | reversível ao doador, reversível ao tomador |
| `StructuredNote` | `Underlying` (1 a n, instrumento opcional) | modalidade (nominal protegido ou em risco), percentual protegido, emissor |
| `FlexibleOption` | `Option` (1 a n) | no componente: tipo, estilo, strike, barreiras |
| `Forward` | `Underlying` (1) | preço a termo, prazo |

Os campos são ponto de partida para validar com o negócio na T-01.

## Riscos e aberturas

- **Primeira fonte real** a definir. O modelo pode precisar de campos que só o sistema de origem mostra.
- **`Manual` em oferta** pode pesar se o preço mudar todo dia; a política por fonte resolve sem deploy.
- **COE no cadastro:** `instrumentRef` cobre o caso; se o Inoa o cadastra ou não, confirmar com amostra.
- **Suitability e regras de distribuição** ficam no sistema de venda. `Disponível` aqui não significa adequado ao cliente.
