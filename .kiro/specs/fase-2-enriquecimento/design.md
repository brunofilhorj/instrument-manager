# Design — Fase 2

Fonte de verdade: `docs/spec/01-servicos.md` (Pricing, Related Products Linker, Enrichers), `02-modelo.md` (facetas), `03-identidade.md` (referência pendente), `04-survivorship.md`, `06-fonte-nelogica.md`, `07-fonte-inoa.md` (preço no payload), `08-preco-e-fontes.md` (seleção e divergência, faceta externa, escopo por fonte), `09-eventos.md` e `10-infra-e-configuracao.md`. Este documento só decide o que a Fase 2 concreta. O ponto de partida é o código da Fase 1 em `main`.

## Os dois caminhos do enriquecimento

| Caminho | O que entra | Mecanismo | Dono | Exemplo na fase |
| --- | --- | --- | --- | --- |
| Cadastral | Campo do instrumento | Claim → survivorship → `ResolvedField` | Master | `issuer.cnpj` da Nelogica |
| Faceta | Dado ligado ao instrumento, com regra própria | Saída do mapeador → identidade → host da faceta → `facet.*` / `price.*` | Host da faceta | Preço (Pricing), produtos relacionados (RelatedProducts) |

A regra para escolher: se o dado descreve o instrumento e deve concorrer com o Inoa, é claim. Se tem ciclo de vida, série temporal ou dono próprio, é faceta.

## Estrutura da solução (Fase 2)

```
src/
  InstrumentManager.Contracts        # + eventos de preço e de produto relacionado, contratos de entrada (Avro)
  InstrumentManager.Domain           # + preço (validação, seleção, divergência, patamar, fechamento), calendário,
                                     #   vínculos de produto relacionado (puro)
  InstrumentManager.Sdk.Enrichers    # novo: IFacetMapper, FacetUpdate, FacetDefinition, RelatedProductEvent
  InstrumentManager.Sources          # + preço no NelogicaMapper e no InoaMapper; mapeadores do BTC da B3 e do contrato
                                     #   de produto relacionado; KafkaInstrumentSource
  InstrumentManager.Landing          # + entrada por fonte (arquivo e Kafka), retenção amostrada da Nelogica
  InstrumentManager.Normalizer       # + rotas por tipo de saída, escopo por faceta, referência pendente, throttle
  InstrumentManager.Pricing          # novo: observações, seleção, fechamento, divergência, patamar, cache
  InstrumentManager.RelatedProducts  # novo: vínculos instrumento–produto (substitui o StrategyLinker do desenho)
  InstrumentManager.Query.Api        # + include=pricing,relatedProducts, série de preço, autorização por faceta
  InstrumentManager.Quality          # + PriceDivergence, PriceLevelChange, PendingReference, Shadow de preço e cobertura
  InstrumentManager.Admin.Web        # + curadoria de preço e calendário
```

Os hosts novos seguem o padrão da Fase 1: `Messaging`, `Registry.Client`, outbox própria, OpenTelemetry e autenticação. O Enrichers.Host fica para a Fase 3, quando entram as análises.

## Fluxo

```
Entradas (Landing, IInstrumentSource por fonte):
  data/inbox/inoa | data/inbox/nelogica + Kafka da Nelogica | data/inbox/b3-btc | im.related-products.inbound.v1
  → raw_batches (retenção amostrada para a Nelogica)
  → Normalizer: mapeador do formato → perfil da fonte (alvo e modo) → identidade
      claims               → instrument.candidate               → Master
      PriceObservation     → im.price.observation.v1 (throttle) → Pricing
      RelatedProductEvent  → im.related-products.received.v1    → RelatedProducts
      sem match            → pending_reference (reprocessa quando o alias chega; expira → dq PendingReference)

Pricing: valida → grava → seleciona → divergência / patamar → selected_price + Redis
         → outbox: price.updated (im.price.v1), price.eod (im.price.eod.v1),
           price.suspect-detected, price.divergence-detected, price.level-change-detected (im.dq.v1)
RelatedProducts → facet.related-products.updated (im.facet.related-products.v1)
Query.Api ← instrument.*, price.*, facet.* (read model + Redis)
Quality ← im.dq.v1 → issue → dq.resolved → Pricing (preço) / Normalizer (pendência descartada)
```

## Decisões

### Plataforma

1. **Registro de faceta.** Tipo novo no Registry `FacetDefinition(Name, SchemaVersion, Owner, Shape, Audiences)`, com `Shape` em `Series | State | Links`. Padrões do código: `pricing` (Series, dono Pricing) e `relatedProducts` (Links, dono RelatedProducts), as duas com audiência `internal`. A Fase 3 registra `modelPricing` e as análises do mesmo jeito.
2. **Escopo por faceta.** `SourceTarget` (Fase 1) ganha `Facet` opcional além de classes e prefixos de caminho, e o `ScopeDecider` decide também por faceta. Perfis padrão do código:

   | Fonte | Alvo | Modo |
   | --- | --- | --- |
   | Inoa | Cadastro das classes da fase | Active |
   | Inoa | Faceta `pricing` | Shadow |
   | Nelogica | Faceta `pricing` | Active (todos os ambientes) |
   | Nelogica | Cadastro | Shadow em `Local` e dev; Off em stag e prod (Fase 1) |
   | `b3-btc` | Faceta `relatedProducts`, tipo `SecuritiesLending` | Active |
   | `related:<sistema>` | Faceta `relatedProducts`, tipos registrados do sistema | Active |

3. **Saída do mapeador.** O `InstrumentClaimSet` já tem `Prices`. Para produto relacionado, o mapeador devolve `RelatedProductEvent` (contrato da decisão 22) por um segundo método opcional, `IRelatedProductMapper`, para não inchar o claim set com pernas de vários instrumentos. O `05-contrato-net.md` registra os dois.
4. **Identidade das facetas.** O Normalizer resolve cada instrumento citado (o do claim set, ou cada perna) pela cascata da Fase 0. Fontes de faceta têm `CanCreateInstruments = false`. A Nelogica tem `CanAddAliases` para `VENDOR_ID`: o `VENDOR:nelogica` vira alias do instrumento resolvido por ISIN ou TICKER. O BTC não acrescenta alias.
5. **Referência pendente.** Tabela `pending_reference` no Normalizer (`id`, `source_id`, `kind` em `Price | RelatedProductLeg`, identificadores normalizados, `batch_id`, `item_key`, `created_at`, `expires_at`, `status`). Ao gravar um alias, o resolvedor procura pendências que casem e reprocessa só aquele item do lote, pelo caminho do `reproject`. Prazo no `SourceProfile` (`PendingReferenceTtl`; padrão 3 dias úteis para Nelogica e 2 dias úteis para BTC). Um job expira as vencidas e emite `dq.conflict-detected` com `Category = PendingReference`. Preço com alta frequência guarda só a pendência mais recente por (fonte, tipo, identificador). A curadoria pode descartar uma pendência (`dq.resolved`, aplicado pelo Normalizer).
6. **Adaptadores de entrada.** O Landing hospeda os `IInstrumentSource` da fase: arquivo por diretório de fonte (Fase 1) e `KafkaInstrumentSource` (grava cada mensagem como lote no Landing antes de confirmar o offset). Nelogica usa os dois; BTC usa arquivo; o contrato de produto relacionado usa Kafka. O Connectors.Host continua fora.

### Enriquecimento cadastral

7. **Campo a campo.** Nada novo no mecanismo: os alvos por prefixo de caminho e o Shadow da Fase 1 já permitem ligar `issuer.cnpj` da Nelogica. A fase entrega a política e o roteiro: `issuer.cnpj` com `SourceOrder = [inoa, nelogica]` nas classes de ação; o perfil padrão continua o da Fase 1; ligar o campo em Active é uma versão nova do `SourceProfile` com aprovação. O relatório Shadow ganha a visão de cobertura por campo (quantos instrumentos a fonte cobre onde a Active não tem valor), que é o argumento para ligar. Os fixtures sintéticos da Nelogica (Fase 1) já trazem CNPJ para o ENBR3F.
8. **Origem comum.** Se a fonte ligada tem o mesmo `UpstreamOrigin` do Inoa, a concordância entre as duas não vira Corroborated (regra do `02-modelo.md`). Para Nelogica, a origem é a confirmar; até lá, `UpstreamOrigin` desconhecido.

### Preço

9. **Observação.** Tabela `price_observation` no banco do Pricing, particionada por mês de `as_of` (particionamento declarativo; um job cria a partição do mês seguinte). Colunas: `observation_id`, `instrument_id`, `price_type`, `value`, `currency`, `as_of`, `received_at`, `source_id`, `basis`, `mode`, `status`, `suspect_reasons`, `derived`, `batch_id`. Idempotência por (`instrument_id`, `price_type`, `source_id`, `as_of`, `value`). Retenção proposta: 24 meses de Close e 90 dias de Last, configurável.
10. **Nelogica.** O `NelogicaMapper` (Fase 1) passa a emitir a observação Last (`AsOf = updatedAt`); zero e sentinela descartados. O Normalizer calcula o hash cadastral sem `lastPrice`, `updatedAt` e `createdAt`; igual ao anterior, não emite claims e reafirma no máximo a cada `ReaffirmInterval` (padrão 4 h). Throttle por instrumento (`PriceThrottle`, padrão 15 s, a última do intervalo vence). Retenção amostrada no Landing: um raw por instrumento por minuto por 30 dias, e todo raw que muda o hash cadastral por 12 meses (`10-infra-e-configuracao.md`). Match: `VENDOR:nelogica`, ISIN, TICKER com venue.
11. **Inoa em Shadow.** O `InoaMapper` emite observação Close com `lastClosingPrice`; a data de `lastClosingPriceDateTime` é lida como data de calendário (sem fuso) e o `AsOf` gravado é o corte do fechamento nesse dia em São Paulo. `lastPrice` e `lastAvgPrice` continuam fora. Esses campos já estão fora do hash cadastral.
12. **Validação (pura).** `PriceValidator.Validate(observation, instrument, lastGood, thresholds, now)` devolve Valid ou Suspect com motivos: `NonPositive`, `CurrencyMismatch`, `FutureAsOf` (tolerância 5 min), `TooOld` (acima de `MaxObservationAge` do tipo), `JumpFromLastGood` (variação relativa acima de `MaxJump` da classe). Sem último bom não há teste de salto; a divergência entre fontes cobre esse caso.
13. **Seleção (pura).** `PriceSelector.Select(policy, observations, current, now)` percorre a lista ordenada de (fonte, base, `MaxAge`) e escolhe a primeira observação Active e Valid dentro da idade. Sem elegível: mantém a vigente com `Stale = true`; passado `UnavailableAfter`, indisponível. Override da curadoria dentro da validade vence. Shadow nunca é selecionado.
14. **Mudança de patamar (pura).** `PriceLevelChangeDetector`: se as últimas `ConfirmJumpAfter` observações Suspect por `JumpFromLastGood` da fonte prioritária (padrão 5) estão dentro de `SoftDivergence` entre si, ou se o fechamento do dia é Suspect por salto, emite `price.level-change-detected`. A Quality abre `PriceLevelChange` (uma por instrumento e tipo); a decisão de aceitar grava um override com a observação mais recente, que vira o último bom e passa a ser a base do salto. Uma observação absurda isolada (0,00 ou 1000,00 sobre 10,00) não abre issue: só fica Suspect. Sem eventos corporativos nesta fase, um desdobramento real chega por este caminho.
15. **Divergência (pura).** `PriceDivergenceDetector` compara observações Valid do mesmo instrumento, tipo e data de pregão (Close) ou janela (`LastWindow`, padrão 5 min, para Last), pela diferença relativa contra a mediana. Acima de `SoftDivergence`: marca `Divergent` e emite `price.divergence-detected` com severidade Soft. Acima de `HardDivergence` entre fontes Active: `HoldLastGood` (o último bom continua vigente), severidade Hard. Com fonte Shadow: evento com `Mode = Shadow`, nada muda no vigente. Mesmo `UpstreamOrigin` não conta como confirmação independente.
16. **Fechamento derivado.** Job do Pricing no `EodCutoff` (padrão 18h30 de São Paulo) de cada dia de pregão: grava o Close da Nelogica a partir do último Last Active e Valid do dia (`derived = true`), seleciona o Close, compara com os demais Close do dia e emite `price.eod`. Dia sem pregão não gera fechamento. Rodar de novo não duplica.
17. **Políticas e limiares no Registry.** Tipos novos: `PriceSelectionPolicy` (classe × tipo → lista de fonte, base e `MaxAge`, mais `UnavailableAfter`), `PriceThresholds` (classe → `MaxJump`, `SoftDivergence`, `HardDivergence`, `MaxObservationAge`, `LastWindow`, `ConfirmJumpAfter`), `PriceThrottle` e `TradingCalendar`. Mudança de política de seleção recalcula o vigente a partir das observações gravadas. Padrões do código, a validar com o negócio:

    | Classe | Last: fonte, `MaxAge` | Close: fonte, `MaxAge` | `UnavailableAfter` | `MaxJump` | Soft | Hard |
    | --- | --- | --- | --- | --- | --- | --- |
    | Ações, units, BDRs, FIIs, ETFs | nelogica Market, 30 min | nelogica Market, 1 dia útil | 5 dias úteis | 30% | 1% | 5% |
    | CDB | — | — | — | — | — | — |

    `MaxObservationAge`: Last 1 dia, Close 5 dias úteis. O exemplo do usuário (10,00 → 1000,00) é salto de 9.900%; 10,00 → 0,00 cai em `NonPositive`.
18. **Calendário de pregão.** `TradingCalendar` puro no Domain (`IsTradingDay`, `NextTradingDay`, `AddTradingDays`) sobre os dias sem pregão do tipo `TradingCalendar` do Registry, por ano, com semente em `ops/calendars/b3.json` mantida à mão a partir do calendário publicado pela B3 e mudança com aprovação. Sem a configuração, segunda a sexta. O SLA da Quality (Fase 1) passa a usar o mesmo calendário. Os eventos corporativos e o calendário de vencimentos ficam para a última fase.
19. **Cache.** O Pricing grava o vigente em `selected_price` e no Redis (`price:{instrumentId}:{type}`) depois do commit. A Query API lê do Redis e, na falta, do seu read model de preço (alimentado por `price.updated` e `price.eod`). Redis fora não derruba nada.
20. **Eventos de preço.** `price.updated` em `im.price.v1` (chave `InstrumentId:PriceType`, com `Stale`, `Divergent`, `Held` e `Derived`, throttle na saída); `price.eod` em `im.price.eod.v1`; `price.suspect-detected`, `price.divergence-detected` e `price.level-change-detected` em `im.dq.v1`, porque o consumidor é a Quality e o `im.price.v1` tem volume alto. Todos pela outbox do Pricing.
21. **Curadoria de preço.** A Quality abre `PriceDivergence` (Hard e Active) e `PriceLevelChange`. A divergência Shadow alimenta a seção de preço do relatório Shadow, sem issue. A decisão sai como `dq.resolved` (`Category` correspondente, `ObservationId` ou `KeepLastGood`, `ValidTo`), consumido pelo Pricing, que grava `price_override` e reseleciona. Os contratos `dq.*` ganham só campos opcionais e categorias novas, verificados pelo teste de compatibilidade da Fase 1.

### Produtos relacionados

22. **Contrato genérico.** Generaliza o `StrategyEvent` do `09-eventos.md`:

    ```
    public sealed record RelatedProductEvent(
        string System, string ProductType, string ProductId, RelatedProductState State,
        IReadOnlyList<RelatedProductLeg> Legs, JsonElement? Attributes, string? AttributesSection,
        DateTimeOffset OccurredAt);
    public sealed record RelatedProductLeg(IdentifierRef Instrument, string Role);
    public sealed record RelatedProductSnapshot(
        string System, string ProductType, IReadOnlyList<RelatedProductEvent> Open, DateTimeOffset AsOf);
    ```

    `State` em `Opened | Changed | Closed`. `AttributesSection`, quando presente, atualiza só aquela seção dos atributos (o BTC usa `openPosition` e `registeredLoans`). Tipos registrados no Registry (`RelatedProductType`: nome, schema dos atributos, papéis válidos, sistemas autorizados). Padrões: `SecuritiesLending` (papel `Underlying`) e `StructuredOperation` (papéis `Leg`, `Underlying`, `Hedge`). Termo, operações da tesouraria e outros entram registrando o tipo. Schema Avro no tópico de entrada `im.related-products.inbound.v1` (chave `System:ProductId`) para sistemas que publicam em Kafka; outros transportes usam mapeador para o mesmo contrato.
23. **Host RelatedProducts.** Substitui o StrategyLinker do desenho (estratégias viram um tipo de produto). Tabela `related_product` (sistema, tipo, id, estado, atributos JSON, `as_of`, `last_occurred_at`) e `related_product_leg` (produto, instrumento, papel). Aplica evento só se `OccurredAt` for posterior ao último aplicado do produto. Snapshot fecha os produtos abertos do mesmo sistema e tipo ausentes nele (motivo `Reconciliation`). Perna pendente fica na referência pendente e é vinculada quando o instrumento chega. Emite `facet.related-products.updated` por instrumento com os produtos ativos resumidos e `version`, em `im.facet.related-products.v1` (compactado por `InstrumentId`). Nunca chama os sistemas de origem.
24. **BTC da B3.** Fonte `b3-btc`, entrada por arquivo em `data/inbox/b3-btc`. Dois formatos, um mapeador cada, conforme os glossários públicos da B3:

    | Arquivo (nome publicado) | Colunas | Saída |
    | --- | --- | --- |
    | Empréstimos de Ativos – Posição em Aberto-DD-MM-AAAA | Data (só em consulta por período), Ticker, ISIN, Empresa ou Fundo, Tipo, Mercado, Saldo em quantidade do ativo, Preço Médio, Saldo em R$ | `RelatedProductSnapshot` de `SecuritiesLending`: um produto por ticker (`ProductId = btc:<ticker>`), perna `Underlying`, seção `openPosition` com uma linha por mercado |
    | Empréstimos de Ativos – Empréstimos Registrados-DD-MM-AAAA | Data, Ticker, ISIN, Empresa ou Fundo, Mercado, Número de Contratos, Quantidade de Ativos, Valor em R$, Taxa Mínima, Média ponderada e Máxima doador e tomador | `RelatedProductEvent` `Changed` (ou `Opened`, se o produto não existe) com a seção `registeredLoans` por mercado |

    A data do pregão vem da coluna Data ou, sem ela, do nome do arquivo. Mercados: Registro, Neg. Eletrônica D+0, Neg. Eletrônica D+1, ETF de Renda Fixa. Taxas são percentuais ao ano, base 252 (página de empréstimo de ativos da B3), guardadas como `decimal` sem conversão. "Empresa ou Fundo" e "Tipo" não viram claim (a fonte é de faceta). O identificador da perna é TICKER (venue BVMF) com ISIN como apoio. Linha inválida (ticker vazio, quantidade negativa, número ilegível) é descartada com motivo; o arquivo segue. Separador, decimal e codificação do CSV não estão nos glossários: o mapeador é configurável e o leiaute é fixado com um arquivo real na T-21.
25. **BTC sem coleta automática.** A página do Boletim Diário da B3 diz que os dados são para consulta informativa e veda coleta automatizada. Nesta fase o arquivo é baixado por uma pessoa e colocado na pasta de entrada; não há robô de download. Antes de produção, o uso e a redistribuição interna precisam ser confirmados com a B3 ou com o jurídico (item "Direitos de uso" do `14-checklist.md`). A `FacetDefinition` de `relatedProducts` fica restrita à audiência `internal`.
26. **Operação estruturada pelo contrato.** Fixture sintético (`samples/synthetic/related-products/`) com uma operação estruturada aberta, alterada e fechada, ENBR3 como perna, publicado em `im.related-products.inbound.v1` nos testes e no roteiro. Nenhuma integração real.
27. **Consulta.** `include=relatedProducts` devolve `{ "<tipo>": [ { system, productId, role, state, asOf, attributes } ] }` com os produtos ativos; `relatedProducts.type` filtra. `GET /instruments/{id}/related-products?state=all` devolve também os fechados.

### Tópicos e fixtures

28. **Tópicos novos**, criados pelo init do compose e por IaC na AWS:

    | Tópico | Chave | Política |
    | --- | --- | --- |
    | `im.price.observation.v1` | InstrumentId | retenção 3 dias (interno) |
    | `im.price.v1` | InstrumentId:PriceType | retenção 7 dias |
    | `im.price.eod.v1` | InstrumentId | retenção 30 dias |
    | `im.related-products.inbound.v1` | System:ProductId | retenção 7 dias (entrada) |
    | `im.related-products.received.v1` | System:ProductId | retenção 3 dias (interno) |
    | `im.facet.related-products.v1` | InstrumentId | compactado |
    | `nelogica.instruments` | id da Nelogica | só no compose, simula o wrapper |

29. **Fixtures sintéticos** em `samples/synthetic/` (os de `samples/inoa` e `samples/nelogica` são reais): Nelogica com preço para ENBR3F (sequências do requisito 3.5 e 4.9) e um ticker inexistente; BTC nos dois leiautes do glossário com ENBR3, ENBR3F e um ticker inexistente, em dois dias seguidos; operação estruturada. Quando houver arquivo real do BTC, ele vai para `samples/b3-btc/`.

## Componentes principais

### Domain (puro)

- `PriceObservation`, `PriceValidator`, `PriceSelector`, `PriceLevelChangeDetector`, `PriceDivergenceDetector`, `EodCloseBuilder`.
- `TradingCalendar`.
- `RelatedProductReducer` (evento ou snapshot + estado atual → estado novo e instrumentos afetados).

### Sources

- `NelogicaMapper` (observação Last), `InoaMapper` (observação Close Shadow).
- `B3BtcOpenPositionMapper`, `B3BtcRegisteredLoansMapper`, `RelatedProductEventMapper`.
- `KafkaInstrumentSource`.

### Hosts novos

- **Pricing:** consumidor de `im.price.observation.v1` e `dq.resolved`; tabelas da decisão 9, `selected_price`, `price_override`; jobs de fechamento e de partição; Redis; outbox.
- **RelatedProducts:** consumidor de `im.related-products.received.v1`; tabelas da decisão 23; outbox.

## Testes

- **Unit (Domain):** cada motivo de validação; seleção (ordem, idade, defasado, indisponível, override, Shadow nunca selecionado); patamar (isolado não abre, consistente abre, aceite muda a base); divergência (leve, dura, Shadow, mesma origem); fechamento derivado; calendário; reducer (ordem, seção de atributos, snapshot).
- **Sources:** `NelogicaMapper` e `InoaMapper` com samples e fixtures; mapeadores do BTC com os fixtures e, depois da T-21, com o arquivo real.
- **Contracts:** round-trip Avro e compatibilidade dos schemas novos e alterados.
- **Integration:** Testcontainers com PostgreSQL, Kafka, Schema Registry e Redis. Preço ponta a ponta até `price.updated`; 0,00 e 1000,00 sobre 10,00; patamar aceito; fechamento e divergência Shadow; divergência dura com o Inoa em Active só no teste; referência pendente resolvida e expirada; `issuer.cnpj` ligado; BTC em dois dias; operação estruturada aberta e fechada; autorização por faceta.
- **Admin.Web:** Vitest nas telas novas; fluxo completo no compose.

## Riscos e aberturas

- **Transporte e volume da Nelogica** seguem sem resposta (`06-fonte-nelogica.md`). Throttle e retenção amostrada protegem o Landing; o dimensionamento fica para o payload real.
- **Limiares de preço** (decisões 14 e 17) são proposta para validar com o negócio e risco; todos no Registry.
- **Sem eventos corporativos**, um desdobramento aparece como mudança de patamar e depende da curadoria. Quando os eventos entrarem (última fase), o evento aplicado passa a justificar o salto.
- **BTC:** direitos de uso e redistribuição a confirmar (decisão 25); leiaute do CSV a fixar com arquivo real; a metodologia da taxa média mudou em 02/02/2026 (comunicado da B3), então séries antigas e novas não são comparáveis sem ressalva.
- **Calendário** mantido à mão até haver fonte automática.
- **Fixtures sintéticos** provam o mecanismo da Nelogica e das operações estruturadas, não a qualidade das fontes reais.
