# Tasks — Fase 2.2 (pricing)

Ordem sequencial. Cada tarefa termina com build + testes verdes. Um commit pequeno por task, só quando o usuário pedir.

**Pré-requisito:** `fase-2.1-esteira-enriquecimento` T-16. Se não estiver concluída, avise e pare.

**Como executar:** `./scripts/task.sh fase-2.2-pricing T-NN` — extrai só o bloco. Não abra este arquivo inteiro.

| Grupo | Foco | Tasks |
|------|------|-------|
| 1 | Preparo da esteira e da identidade | T-01 → T-02 |
| 2 | Modelo e regras puras | T-03 → T-05 |
| 3 | Aplicação, vigente e divergência | T-06 → T-08 |
| 4 | Consulta e Web | T-09 → T-10 |
| 5 | Fechamento | T-11 |

---

## Grupo 1 — Preparo da esteira e da identidade

- [ ] T-01 — Código da fonte na identidade

**Objetivo:** Fonte que só manda o código dela encontra o instrumento.

**Entradas:** `requirements.md` §6 (6.1 e 6.4); `design.md` (decisão 23); `docs/spec/03-identidade.md`; `AliasCascadeResolver`

**Passos:**
1. Passo `SourceCode` na cascata, escopado por fonte, e em `ResolveReference`.
2. Testes puros: mesma fonte, outra fonte, conflito com ISIN, ISIN com duas linhas, ticker desconhecido.
3. Integração: alias gravado pelo primeiro item, segundo item só com o código, pendência que se resolve quando o código chega.

**Saída:** Critérios 6.4 de identidade verdes.

---

- [ ] T-02 — Contexto do tipo na esteira

**Objetivo:** A regra de um tipo enxerga o que já está gravado e os dados do instrumento.

**Entradas:** `requirements.md` §6 (6.2 a 6.4); `design.md` (decisões 20 a 22); `EnrichmentPipeline`, `Sdk.Enrichers`; `docs/spec/05-contrato-net.md`

**Passos:**
1. `IStatefulHandler`, `EnrichmentContext.State` e trava por instrumento, na recepção, na decisão e na revalidação dos agrupados.
2. Consumidor de `im.instrument.state.v1`, `enrichment_instrument` na `V001` do Enrichment e `EnrichmentContext.Instruments`.
3. `DeclineHoldsFor(item)`.
4. Integração com um tipo fictício: estado de outra fonte, dois itens simultâneos do mesmo instrumento, estado de instrumento fora de ordem, prazo por classe.

**Saída:** Critérios 6.4 da esteira verdes; testes da 2.1 verdes.

---

## Grupo 2 — Modelo e regras puras

- [ ] T-03 — Tipo `pricing`, contrato e fixtures

**Objetivo:** Foto de preço definida e aceita pela esteira.

**Entradas:** `requirements.md` (Campos); `design.md` (decisões 1 a 4 e 13); `src/InstrumentManager.Sources/PriceObservation.cs`

**Passos:**
1. `PriceType`, `PriceBasis`, `PriceUnit`, `RateKind` e `PriceSnapshot` no Domain; remover os tipos antigos de `Sources`.
2. JSON Schema e semente do `EnrichmentType` e da `EnrichmentPolicy` (`ManualOnException`).
3. `price.updated` em C# e Avro; tópico no init do compose.
4. Fixtures sintéticos: ação com pregão completo, renda fixa com PU e taxa, sequências dos critérios 2.3, 3.6 e 4.5.
5. Atualizar `02-modelo.md` se algo mudar.

**Saída:** Schema aceita os fixtures bons e recusa os ruins.

---

- [ ] T-04 — Validação

**Objetivo:** Classificar a foto em válida, suspeita ou inválida.

**Entradas:** T-02, T-03; `requirements.md` §2; `design.md` (decisões 5 a 7)

**Passos:**
1. `PriceValidator` puro e `PriceThresholds` no Domain e no Registry.
2. Teste por motivo, sem último bom, sem moeda conhecida e com taxa negativa.

**Saída:** Validação testada.

---

- [ ] T-05 — Seleção

**Objetivo:** Escolher o preço vigente por política.

**Entradas:** T-03; `requirements.md` §3; `design.md` (decisões 8 a 10 e 12); `BusinessCalendar`

**Passos:**
1. `PriceSelectionPolicy` no Domain e no Registry.
2. `PriceSelector`, estado por idade, `reselect_at` e variação percentual, puros.
3. Testes do critério 3.6, da falta de política e de duas unidades do mesmo tipo.

**Saída:** Seleção testada.

---

## Grupo 3 — Aplicação, vigente e divergência

- [ ] T-06 — PricingHandler e persistência

**Objetivo:** Foto aprovada vira observação e atualiza o vigente.

**Entradas:** T-04, T-05; `requirements.md` §1; `design.md` (decisões 1, 11, 13, 20 e 21)

**Passos:**
1. Biblioteca `InstrumentManager.Pricing` com as tabelas, partições e job.
2. `PricingHandler` (`ISeriesHandler` e `IStatefulHandler`) na transação da esteira; `price.updated` só quando o vigente muda.
3. Dois itens do mesmo instrumento ao mesmo tempo não corrompem o vigente (trava da T-02).
4. Integração: reenvio, correção no mesmo `asOf`, 0,00 e 1000,00 sobre 10,00.

**Saída:** Foto sintética chega a `selected_price`.

---

- [ ] T-07 — Patamar novo, tempo e mudança de política

**Objetivo:** Salto real tem saída, o vigente troca com o tempo e política nova vale para o passado.

**Entradas:** T-06; `design.md` (decisões 6, 8, 10 e 22)

**Passos:**
1. Equivalência com o recusado e `DeclineCooldown`.
2. Worker de `reselect_at`, com intervalo configurável e métrica de atraso.
3. Recalcular o vigente ao mudar `PriceSelectionPolicy`.
4. Integração da troca por tempo, sem observação nova, com `price.updated`.
5. Integração do critério 2.3 completo, com a fonte enviando durante a decisão.

**Saída:** Critérios 2.3 e 3.6 verdes.

---

- [ ] T-08 — Divergência entre fontes

**Objetivo:** Avisar o curador quando duas fontes discordam e aplicar a decisão dele.

**Entradas:** T-07; `requirements.md` §4; `design.md` (decisões 15 a 19); `IssueStore` e notificações da Quality

**Passos:**
1. `PriceDivergenceDetector` puro e os limiares em `PriceThresholds`, com teste de cada regra de comparação.
2. Categoria `PriceDivergence` e campos da decisão em `dq.resolved`, na `v1`, com round-trip.
3. Quality: uma issue por instrumento, tipo e unidade, atualização, subida de nível, aviso e fechamento automático.
4. `price_source_override`, `KeepCurrent` e `UseSource` com validade, que entra no `reselect_at`.
5. Integração do critério 4.5 com duas fontes sintéticas.

**Saída:** Critérios 4.5 verdes.

---

## Grupo 4 — Consulta e Web

- [ ] T-09 — Consulta de preço

**Objetivo:** Vigente e histórico na Query API.

**Entradas:** T-08; `requirements.md` §5

**Passos:**
1. `include=pricing` com estado, variação e divergência.
2. `GET /instruments/{id}/prices` paginado, com a mesma autorização do tipo.
3. Coleção `.http`.

**Saída:** Requisitos 5.1 e 5.2 com teste.

---

- [ ] T-10 — Preço na Admin.Web

**Objetivo:** Curador decide preço com contexto.

**Entradas:** T-08; telas de aprovação da 2.1

**Passos:**
1. Detalhe do item `pricing`: vigente, proposto, variação, motivo e quantidade agrupada.
2. Detalhe da divergência: valor, fonte e hora de cada lado, desvio; confirmar o vigente ou usar a outra fonte até uma data.
3. Propor `PriceSelectionPolicy` e `PriceThresholds`.
4. Vitest.

**Saída:** Critérios 2.3 e 4.5 executados pela Web no compose.

---

## Grupo 5 — Fechamento

- [ ] T-11 — Observabilidade, roteiro e critérios de saída

**Objetivo:** Fechar a fase.

**Entradas:** `requirements.md` §7; `ops/grafana/`; README; `docs/spec/`

**Passos:**
1. Métricas: observações por fonte, suspeitos por motivo, vigentes defasados e indisponíveis, sem política, divergências abertas por nível. Painel e alerta.
2. Roteiro do README com a fonte sintética.
3. Testes dos critérios sem cobertura; `docs/spec/`, checklist e roadmap.

**Saída:** Suíte completa verde; roteiro executado do zero.
