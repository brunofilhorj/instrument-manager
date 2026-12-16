# Tasks — Fase 2 (enriquecimento)

Ordem sequencial. Cada tarefa termina com build + testes verdes. Um commit pequeno por task, só quando o usuário pedir.

**Pré-requisito:** Fase 1 concluída (`fase-1-confianca` T-32). Se não estiver, avise e pare.

**Como executar:** `./scripts/task.sh fase-2-enriquecimento T-NN` — extrai só o bloco. Não abra este arquivo inteiro.

| Grupo | Foco | Tasks |
|------|------|-------|
| 1 | Fundação: contratos, infra, Registry, fixtures | T-01 → T-04 |
| 2 | Plataforma de enriquecimento | T-05 → T-07 |
| 3 | Enriquecimento cadastral | T-08 |
| 4 | Preço | T-09 → T-17 |
| 5 | Produtos relacionados | T-18 → T-22 |
| 6 | Admin.Web | T-23 |
| 7 | Observabilidade | T-24 |
| 8 | Fechamento | T-25 → T-26 |

---

## Grupo 1 — Fundação

- [ ] T-01 — Contratos e schemas Avro da fase

**Objetivo:** Eventos e contratos de entrada novos em C# e Avro, compatíveis para trás.

**Entradas:** `requirements.md` §3, §4, §6; `design.md` (decisões 20, 21, 22, 28); `docs/spec/09-eventos.md`; `src/InstrumentManager.Contracts`

**Passos:**
1. Records e `.avsc` (v1): `PriceObserved` (interno), `PriceUpdated`, `PriceEod`, `PriceSuspectDetected`, `PriceDivergenceDetected`, `PriceLevelChangeDetected`, `RelatedProductReceived` (interno), `FacetRelatedProductsUpdated`.
2. Contratos de entrada com `.avsc`: `RelatedProductEvent`, `RelatedProductSnapshot`.
3. `DqConflictDetected` e `DqResolved`: categorias `PriceDivergence`, `PriceLevelChange` e `PendingReference`; campos opcionais `ObservationId`, `PriceType`, `KeepLastGood`. Nova versão do `.avsc` só com campos opcionais com default.
4. `PriceType`, `Basis`, `PriceStatus`, `RelatedProductState`.
5. Round-trip Avro de todos e o teste de compatibilidade da Fase 1 cobrindo as versões novas.

**Saída:** Contratos prontos; compatibilidade verde.

---

- [ ] T-02 — Tópicos, Redis e hosts vazios no compose

**Objetivo:** Infra local da Fase 2 de pé.

**Entradas:** `design.md` (decisão 28, Estrutura), `docker-compose.yml`, `docs/spec/10-infra-e-configuracao.md`

**Passos:**
1. Init de tópicos com os da decisão 28.
2. Redis (ou Valkey) no compose, porta só na interface local, senha no `.env`.
3. Projetos `InstrumentManager.Pricing`, `InstrumentManager.RelatedProducts` e `InstrumentManager.Sdk.Enrichers`, com o esqueleto dos hosts da Fase 1 (Messaging, Registry.Client, OpenTelemetry, health check, banco próprio com migração vazia).
4. README da solução com portas e serviços novos.

**Saída:** `docker compose up` sobe a Fase 1 como antes, mais os tópicos, o Redis e os dois hosts saudáveis sem fazer nada.

---

- [ ] T-03 — Registry: tipos novos e perfis padrão

**Objetivo:** Facetas, preço, calendário e produtos relacionados configuráveis.

**Entradas:** `design.md` (decisões 1, 2, 5, 10, 17, 18, 22); código do Registry e do `Registry.Client` da Fase 1

**Passos:**
1. Tipos `FacetDefinition`, `PriceSelectionPolicy`, `PriceThresholds`, `PriceThrottle`, `TradingCalendar` e `RelatedProductType`, com validação de conteúdo no Admin.Api e o mesmo ciclo de aprovação.
2. `SourceTarget.Facet` opcional; `ScopeDecider` decide por faceta (testes).
3. `SourceProfile` ganha `PendingReferenceTtl` e `ReaffirmInterval`.
4. Padrões do código: perfis da decisão 2, limiares da decisão 17, throttle de 15 s, facetas `pricing` e `relatedProducts`, tipos `SecuritiesLending` e `StructuredOperation`.
5. Atualizar `docs/spec/10-infra-e-configuracao.md` (tabela do que é configurável).

**Saída:** Configuração nova carregada pelos hosts, com fallback no padrão do código.

---

- [ ] T-04 — Fixtures sintéticos

**Objetivo:** Dados de teste das fontes sem payload real.

**Entradas:** `design.md` (decisões 24 e 29); `samples/nelogica/instrument.schema-example.json`; `samples/inoa/equities.json`

**Passos:**
1. `samples/synthetic/README.md` dizendo o que é sintético e de onde vem a forma.
2. Nelogica: ENBR3F com as sequências dos requisitos 3.5 e 4.9 (10,00 → 0,00; 10,00 → 1000,00; 20,00 consistente; fechamento 12,00), variante só com preço mudado, e um ticker inexistente.
3. BTC nos dois leiautes do glossário da B3, dois dias seguidos, com ENBR3, ENBR3F e um ticker inexistente (que some no segundo dia).
4. Operação estruturada aberta, alterada e fechada, com ENBR3 como perna.

**Saída:** Fixtures versionados, usados a partir da T-05.

---

## Grupo 2 — Plataforma de enriquecimento

- [ ] T-05 — Rotas do Normalizer e entrada por Kafka

**Objetivo:** Cada saída do mapeador chega ao dono da faceta.

**Entradas:** T-01, T-03; `design.md` (decisões 2, 3, 4, 6); `IInstrumentMapper`, `CandidateProcessor`; `docs/spec/05-contrato-net.md`

**Passos:**
1. `IRelatedProductMapper` (opcional ao lado do `IInstrumentMapper`); registrar no `05-contrato-net.md`.
2. Escopo por faceta: Off descarta com motivo e métrica; Shadow marca o `Mode`.
3. Identidade para observações e pernas, sem criar instrumento; `CanAddAliases` de `VENDOR_ID` para a Nelogica.
4. Publicação em `im.price.observation.v1` e `im.related-products.received.v1`.
5. `KafkaInstrumentSource` no Landing (grava no Landing antes de confirmar o offset), com teste.

**Saída:** Rotas testadas com mapeadores falsos; nenhum dono consome ainda.

---

- [ ] T-06 — Referência pendente

**Objetivo:** Fonte que não cria instrumento espera o alias, sem fantasma.

**Entradas:** T-05; `requirements.md` 1.4; `design.md` (decisão 5); `docs/spec/03-identidade.md` (ajuste 4); comando `reproject`

**Passos:**
1. Migração `pending_reference`; só a mais recente por (fonte, tipo, identificador) para preço.
2. Sem match em fonte de faceta → pendência do tipo certo (`Price`, `RelatedProductLeg`).
3. Ao gravar alias, reprocessar só o item pendente pelo caminho do `reproject`.
4. Job de expiração com `TimeProvider`: `dq.conflict-detected` com `Category = PendingReference`; Quality abre a issue; descarte pela curadoria aplicado pelo Normalizer.
5. Testes dos critérios 1.6 (pendência resolvida e expirada) com um mapeador de teste.

**Saída:** Critérios 1.6 de referência pendente verdes.

---

- [ ] T-07 — Faceta na Query API e autorização

**Objetivo:** `include=<faceta>` genérico, respeitando a `FacetDefinition`.

**Entradas:** T-03; `requirements.md` 1.1 e 1.5; `design.md` (decisão 1); autenticação e audiência da Fase 1

**Passos:**
1. `Sdk.Enrichers`: `IFacetMapper`, `FacetUpdate`, `FacetDefinition` (o do `08-preco-e-fontes.md`).
2. Query: `include=` lista facetas registradas; faceta não registrada → `400` com motivo; audiência não autorizada → resposta sem a faceta.
3. Ponto de extensão para cada faceta compor o read model (preço e produtos relacionados entram nas tasks deles).
4. Testes com uma faceta falsa.

**Saída:** Critérios 1.6 de registro e audiência verdes.

---

## Grupo 3 — Enriquecimento cadastral

- [ ] T-08 — Campo cadastral de uma segunda fonte

**Objetivo:** Ligar `issuer.cnpj` da Nelogica campo a campo, com Shadow antes.

**Entradas:** `requirements.md` §2; `design.md` (decisões 7 e 8); Shadow e relatório da Fase 1; fixtures da Nelogica da Fase 1; `docs/spec/04-survivorship.md`

**Passos:**
1. Política padrão de `issuer.cnpj` nas classes de ação com `SourceOrder = [inoa, nelogica]`.
2. Relatório Shadow com cobertura por campo (instrumentos onde a fonte tem valor e a Active não).
3. Integração: Shadow → cobertura; proposta e aprovação de Active → `issuer.cnpj` Resolved pela Nelogica e `instrument.updated`; Inoa com CNPJ diferente → resultado conforme a política.
4. Atualizar `08-preco-e-fontes.md` (Escopo e ajuste por fonte) com o roteiro de ligar um campo.

**Saída:** Critérios 2.4 verdes.

---

## Grupo 4 — Preço

- [ ] T-09 — Validação de preço (Domain)

**Objetivo:** Valor absurdo nunca vira vigente.

**Entradas:** `requirements.md` 3.4; `design.md` (decisão 12); `docs/spec/08-preco-e-fontes.md` (Preço: seleção e divergência)

**Passos:**
1. `PriceObservation` e `PriceValidator` puros.
2. Motivos `NonPositive`, `CurrencyMismatch`, `FutureAsOf`, `TooOld`, `JumpFromLastGood`.
3. Testes por motivo, incluindo 10,00 → 0,00 e 10,00 → 1000,00, e sem último bom.

**Saída:** Validação testada.

---

- [ ] T-10 — Seleção, patamar, divergência e fechamento (Domain)

**Objetivo:** Regras de preço vigente como funções puras.

**Entradas:** T-09; `requirements.md` §4; `design.md` (decisões 13 a 18)

**Passos:**
1. `PriceSelector`: ordem da política, `MaxAge`, defasado, indisponível, override, Shadow nunca selecionado.
2. `PriceLevelChangeDetector`: isolado não abre; consistente abre; aceite muda a base.
3. `PriceDivergenceDetector`: Close por data, Last por janela, mediana, leve, dura, Shadow, mesma origem.
4. `EodCloseBuilder` e `TradingCalendar`.
5. Testes de cada caso com os valores do requisito 4.9.

**Saída:** Regras de preço testadas.

---

- [ ] T-11 — Preço da Nelogica

**Objetivo:** `lastPrice` da Nelogica chega ao tópico de observação.

**Entradas:** T-04, T-05; `docs/spec/06-fonte-nelogica.md` (Mesma mensagem, dois ritmos; Identidade e match); `design.md` (decisão 10)

**Passos:**
1. `NelogicaMapper` emite a observação Last; zero e sentinela descartados.
2. Hash cadastral sem `lastPrice`, `updatedAt` e `createdAt`; reafirmação a cada `ReaffirmInterval`.
3. Throttle por instrumento no Normalizer.
4. Entrada por arquivo (`data/inbox/nelogica`) e Kafka (`nelogica.instruments` no compose).
5. Retenção amostrada da Nelogica no Landing (estende a retenção da Fase 1).
6. Testes: preço mudado não gera claim; throttle; ticker inexistente pendente.
7. Atualizar `06-fonte-nelogica.md` (preço Active na Fase 2).

**Saída:** Observações da Nelogica em `im.price.observation.v1`.

---

- [ ] T-12 — Preço do Inoa em Shadow

**Objetivo:** Segunda fonte de preço para comparar.

**Entradas:** T-05; `design.md` (decisão 11); `docs/spec/07-fonte-inoa.md` (achados 8 e 9); samples do Inoa

**Passos:**
1. `InoaMapper` emite observação Close de `lastClosingPrice`; nulo, zero e sentinela não geram observação.
2. Perfil padrão: faceta `pricing` do Inoa em Shadow.
3. Testes com os samples: ENBR3F e IDKAETF11 geram Close; CDB não gera.
4. Atualizar `07-fonte-inoa.md` e `08-preco-e-fontes.md` (papel do Inoa no preço).

**Saída:** Observações Shadow do Inoa no tópico.

---

- [ ] T-13 — Host Pricing: observações e preço vigente

**Objetivo:** Preço vigente com proveniência, persistido e publicado.

**Entradas:** T-10, T-11, T-12; `design.md` (decisões 9, 13, 19, 20); `docs/spec/10-infra-e-configuracao.md` (Preços, Cache)

**Passos:**
1. Migração: `price_observation` particionada por mês, job de partição, `selected_price`, `price_override`.
2. Consumidor de `im.price.observation.v1`: validação, gravação idempotente, seleção.
3. Outbox: `price.updated` (throttle de saída) e `price.suspect-detected`.
4. Redis depois do commit; Redis fora não falha.
5. Recalcular vigente ao receber `policy.changed` de `PriceSelectionPolicy`.
6. Integração: fixture da Nelogica até `price.updated`; 0,00 e 1000,00 sobre 10,00; USD sobre BRL; IDKAETF11 defasado.

**Saída:** Critérios 3.5 verdes.

---

- [ ] T-14 — Fechamento, divergência e mudança de patamar no Pricing

**Objetivo:** Close diário, comparação entre fontes e patamar novo.

**Entradas:** T-13; `design.md` (decisões 14, 15, 16, 18)

**Passos:**
1. Job no `EodCutoff` de cada dia de pregão: Close derivado, seleção, comparação, `price.eod`; idempotente.
2. Divergência: Shadow → evento com `Mode = Shadow`; dura entre Active → `HoldLastGood`; outbox `price.divergence-detected`.
3. Patamar: `price.level-change-detected` pela outbox.
4. Integração: ENBR3F sem divergência; 12,00 contra 10,00 em Shadow; Inoa em Active só no teste → `HoldLastGood`; 20,00 consistente → evento de patamar; defasado e indisponível com `TimeProvider`.

**Saída:** Critério 4.9 (menos as decisões da curadoria) verde.

---

- [ ] T-15 — Curadoria de preço

**Objetivo:** Divergência dura e mudança de patamar têm dono e decisão aplicada.

**Entradas:** T-14; `design.md` (decisão 21); Quality da Fase 1

**Passos:**
1. Quality: issues `PriceDivergence` e `PriceLevelChange` (uma aberta por instrumento e tipo), com SLA do `CurationSla`.
2. Relatório Shadow com seção de preço (sem issue).
3. API de curadoria: escolher observação (com validade) ou `KeepLastGood` → `dq.resolved`.
4. Pricing aplica o override e reseleciona; expirado, volta ao cálculo normal; patamar aceito vira a base do salto.
5. Integração do critério 4.9 completo.

**Saída:** Critério 4.9 verde.

---

- [ ] T-16 — Calendário de pregão

**Objetivo:** Dia de pregão da B3 para o fechamento e o SLA.

**Entradas:** T-03, T-10; `requirements.md` 4.4 e 7.3; `design.md` (decisão 18)

**Passos:**
1. Semente `ops/calendars/b3.json`: pedir ao usuário os anos e conferir com o calendário publicado pela B3 antes de gravar datas.
2. Carga no Registry como versão inicial do `TradingCalendar`; fallback segunda a sexta.
3. Fechamento do Pricing e SLA da Quality usando o calendário.
4. Teste: feriado da semente não gera fechamento.

**Saída:** Hosts usam o mesmo calendário.

---

- [ ] T-17 — Consulta de preço

**Objetivo:** Preço vigente e série na Query API.

**Entradas:** T-07, T-13; `requirements.md` §5; `design.md` (decisões 19 e 20)

**Passos:**
1. Read model de preço a partir de `price.updated` e `price.eod`; leitura do Redis com fallback.
2. `include=pricing` com fonte, base, `AsOf`, defasagem, derivado, divergente e hold.
3. `GET /instruments/{id}/prices?type=&from=&to=`.
4. Coleção `.http` atualizada.

**Saída:** Critério 5.4 verde.

---

## Grupo 5 — Produtos relacionados

- [ ] T-18 — Domain e host RelatedProducts

**Objetivo:** Vínculos instrumento–produto genéricos.

**Entradas:** T-05, T-06; `requirements.md` 6.1 e 6.2; `design.md` (decisões 22 e 23); `docs/spec/01-servicos.md` (Strategy Linker)

**Passos:**
1. `RelatedProductReducer` puro: ordem por `OccurredAt`, seção de atributos, snapshot fecha ausentes; testes.
2. Host: `related_product`, `related_product_leg`, consumo de `im.related-products.received.v1`, validação dos atributos pelo `RelatedProductType`, `facet.related-products.updated` pela outbox.
3. Perna pendente vinculada quando o instrumento chega (pela T-06).
4. Conferir `01-servicos.md`, `02-modelo.md` e `09-eventos.md` (Related Products Linker, já atualizados na spec) com o que foi implementado.

**Saída:** Host testado com eventos montados no teste.

---

- [ ] T-19 — Contrato de entrada e operação estruturada sintética

**Objetivo:** Qualquer sistema publica produto relacionado pelo contrato.

**Entradas:** T-01, T-04, T-18; `design.md` (decisões 22 e 26); `docs/spec/09-eventos.md`

**Passos:**
1. `RelatedProductEventMapper` e entrada por `im.related-products.inbound.v1`.
2. Perfil padrão de `related:<sistema>` (faceta `relatedProducts`, tipos autorizados).
3. Integração com o fixture de operação estruturada: aberta, alterada, fechada.

**Saída:** Critério 6.6 (operação estruturada) verde.

---

- [ ] T-20 — Mapeadores do BTC da B3

**Objetivo:** Os dois arquivos públicos viram produto `SecuritiesLending`.

**Entradas:** T-04, T-18; `requirements.md` 6.3; `design.md` (decisões 24 e 25)

**Passos:**
1. `B3BtcOpenPositionMapper` → snapshot com a seção `openPosition` por mercado.
2. `B3BtcRegisteredLoansMapper` → `Changed`/`Opened` com a seção `registeredLoans` (contratos, quantidade, valor, taxas de doador e tomador).
3. Data do pregão pela coluna Data ou pelo nome do arquivo; separador, decimal e codificação configuráveis; linha inválida descartada com motivo.
4. Entrada por `data/inbox/b3-btc`; perfil padrão `b3-btc`.
5. Testes com os fixtures dos dois dias.

**Saída:** Mapeadores testados com fixtures.

---

- [ ] T-21 — BTC com arquivo real

**Objetivo:** Fixar o leiaute com dado real.

**Entradas:** T-20; `design.md` (decisões 24 e 25)

**Passos:**
1. Pedir ao usuário um par de arquivos reais (posição em aberto e empréstimos registrados do mesmo dia), baixados à mão do Boletim Diário da B3. Não baixar por script.
2. Guardar em `samples/b3-btc/`, ajustar separador, decimal, codificação e nomes de coluna.
3. Testes do mapeador com o arquivo real.
4. Registrar no `14-checklist.md` a pendência de direitos de uso do BTC até a confirmação.

**Saída:** Mapeadores verdes com o arquivo real.

---

- [ ] T-22 — Consulta de produtos relacionados

**Objetivo:** `include=relatedProducts` na Query API.

**Entradas:** T-07, T-19, T-20; `requirements.md` 6.5; `design.md` (decisão 27)

**Passos:**
1. Read model a partir de `facet.related-products.updated`.
2. `include=relatedProducts` agrupado por tipo, filtro `relatedProducts.type`; `GET /instruments/{id}/related-products?state=all`.
3. Integração: BTC em dois dias (produto aberto, taxas acrescentadas, fechado no segundo dia, ticker pendente vinculado depois); operação estruturada.

**Saída:** Critérios 6.6 verdes.

---

## Grupo 6 — Admin.Web

- [ ] T-23 — Curadoria de preço, pendências e calendário na Web

**Objetivo:** Curador decide preço e opera pendências e calendário pela Web.

**Entradas:** T-06, T-15, T-16; `requirements.md` §7; Admin.Web da Fase 1

**Passos:**
1. Fila com `PriceDivergence`, `PriceLevelChange` e `PendingReference`.
2. Detalhe de preço: observações em disputa (fonte, base, `AsOf`, status, motivos), escolher uma com validade ou manter o último bom.
3. Detalhe da pendência: identificadores, fonte, prazo; descartar.
4. Relatório Shadow com cobertura por campo e seção de preço.
5. Tela do calendário: dias sem pregão por ano, propor e aprovar.
6. Vitest nos componentes.

**Saída:** Critério 7.4 verde no compose.

---

## Grupo 7 — Observabilidade

- [ ] T-24 — Métricas, painéis e alertas da Fase 2

**Objetivo:** Preço, pendências e produtos relacionados observáveis.

**Entradas:** `requirements.md` §8; `ops/grafana/` da Fase 1

**Passos:**
1. Métricas do requisito 8.1 nos hosts.
2. Painéis de preço, pendências e produtos relacionados; alertas do requisito 8.2, provisionados por arquivo.
3. Trace do Landing ao `price.updated` com o `BatchId`.

**Saída:** Critério 8.3 verde no compose.

---

## Grupo 8 — Fechamento

- [ ] T-25 — Compose completo e roteiro do README

**Objetivo:** Fase 2 inteira roda localmente com um roteiro reproduzível.

**Entradas:** todas as anteriores, README da solução, `docker-compose.yml`

**Passos:**
1. Compose com Pricing, RelatedProducts e Redis.
2. README: roteiro de preço (fixture da Nelogica → `include=pricing`), valor absurdo, mudança de patamar e divergência na curadoria, `issuer.cnpj` ligado pelo Registry, BTC em dois dias e operação estruturada com `include=relatedProducts`.
3. Coleção `.http` atualizada.

**Saída:** Roteiro executado do zero (`down -v` + `up`) sem passos manuais fora do README (o arquivo de BTC é colocado na pasta como parte do roteiro).

---

- [ ] T-26 — Critérios de saída e docs/spec

**Objetivo:** Validar a seção 9 do `requirements.md` e fechar a documentação.

**Entradas:** `requirements.md` §9, `design.md` (Riscos e aberturas), `docs/spec/`

**Passos:**
1. Teste ponta a ponta por critério de saída que ainda não tenha cobertura direta.
2. Atualizar `docs/spec/` com o que a implementação fixou (facetas, preço, produtos relacionados, BTC) e o `14-checklist.md`.
3. Atualizar o roadmap (`12-fluxo-e-roadmap.md`) com o status da Fase 2 e as aberturas que sobraram.

**Saída:** Suíte completa verde; docs coerentes com o código.
