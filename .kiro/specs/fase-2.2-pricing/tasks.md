# Tasks — Fase 2.2 (pricing)

Ordem sequencial. Cada tarefa termina com build + testes verdes. Um commit pequeno por task, só quando o usuário pedir.

**Pré-requisito:** `fase-2.1-esteira-enriquecimento` T-16. Se não estiver concluída, avise e pare.

**Como executar:** `./scripts/task.sh fase-2.2-pricing T-NN` — extrai só o bloco. Não abra este arquivo inteiro.

| Grupo | Foco | Tasks |
|------|------|-------|
| 1 | Modelo e regras puras | T-01 → T-03 |
| 2 | Aplicação, vigente e divergência | T-04 → T-06 |
| 3 | Consulta e Web | T-07 → T-08 |
| 4 | Fechamento | T-09 |

---

## Grupo 1 — Modelo e regras puras

- [ ] T-01 — Tipo `pricing`, contrato e fixtures

**Objetivo:** Foto de preço definida e aceita pela esteira.

**Entradas:** `requirements.md` (Campos); `design.md` (decisões 1 a 4 e 13); `src/InstrumentManager.Sources/PriceObservation.cs`

**Passos:**
1. `PriceType`, `PriceBasis`, `PriceUnit`, `RateKind` e `PriceSnapshot` no Domain; remover os tipos antigos de `Sources`.
2. JSON Schema e semente do `EnrichmentType` e da `EnrichmentPolicy` (`ManualOnException`).
3. `price.updated` em C# e Avro; tópico no init do compose.
4. Fixtures sintéticos: ação com pregão completo, renda fixa com PU e taxa, sequências dos critérios 2.3, 3.4 e 4.5.
5. Atualizar `02-modelo.md` se algo mudar.

**Saída:** Schema aceita os fixtures bons e recusa os ruins.

---

- [ ] T-02 — Validação

**Objetivo:** Classificar a foto em válida, suspeita ou inválida.

**Entradas:** T-01; `requirements.md` §2; `design.md` (decisões 5 a 7)

**Passos:**
1. `PriceValidator` puro e `PriceThresholds` no Domain e no Registry.
2. Teste por motivo, sem último bom e com taxa negativa.

**Saída:** Validação testada.

---

- [ ] T-03 — Seleção

**Objetivo:** Escolher o preço vigente por política.

**Entradas:** T-01; `requirements.md` §3; `design.md` (decisões 8 a 10 e 12); `BusinessCalendar`

**Passos:**
1. `PriceSelectionPolicy` no Domain e no Registry.
2. `PriceSelector`, estado por idade e variação percentual, puros.
3. Testes do critério 3.4 e da falta de política.

**Saída:** Seleção testada.

---

## Grupo 2 — Aplicação, vigente e divergência

- [ ] T-04 — PricingHandler e persistência

**Objetivo:** Foto aprovada vira observação e atualiza o vigente.

**Entradas:** T-02, T-03; `requirements.md` §1; `design.md` (decisões 1, 11 e 13)

**Passos:**
1. Biblioteca `InstrumentManager.Pricing` com as tabelas, partições e job.
2. `PricingHandler` na transação da esteira; `price.updated` só quando o vigente muda.
3. Dois itens do mesmo instrumento ao mesmo tempo não corrompem o vigente (trava por instrumento).
4. Integração: reenvio, correção no mesmo `asOf`, 0,00 e 1000,00 sobre 10,00.

**Saída:** Foto sintética chega a `selected_price`.

---

- [ ] T-05 — Patamar novo e mudança de política

**Objetivo:** Salto real tem saída e política nova vale para o passado.

**Entradas:** T-04; `design.md` (decisões 6 e 8)

**Passos:**
1. Equivalência com o recusado e `DeclineCooldown`.
2. Recalcular o vigente ao mudar `PriceSelectionPolicy`.
3. Integração do critério 2.3 completo, com a fonte enviando durante a decisão.

**Saída:** Critérios 2.3 e 3.4 verdes.

---

- [ ] T-06 — Divergência entre fontes

**Objetivo:** Avisar o curador quando duas fontes discordam e aplicar a decisão dele.

**Entradas:** T-05; `requirements.md` §4; `design.md` (decisões 15 a 19); `IssueStore` e notificações da Quality

**Passos:**
1. `PriceDivergenceDetector` puro e os limiares em `PriceThresholds`, com teste de cada regra de comparação.
2. Categoria `PriceDivergence`, `dq.conflict-cleared` e campos da decisão em `dq.resolved`, na `v1`, com round-trip.
3. Quality: uma issue por instrumento e tipo, atualização, subida de nível, aviso e fechamento automático.
4. `price_source_override`, `KeepCurrent` e `UseSource` com validade.
5. Integração do critério 4.5 com duas fontes sintéticas.

**Saída:** Critérios 4.5 verdes.

---

## Grupo 3 — Consulta e Web

- [ ] T-07 — Consulta de preço

**Objetivo:** Vigente e histórico na Query API.

**Entradas:** T-06; `requirements.md` §5

**Passos:**
1. `include=pricing` com estado, variação e divergência.
2. `GET /instruments/{id}/prices` paginado, com a mesma autorização do tipo.
3. Coleção `.http`.

**Saída:** Requisitos 5.1 e 5.2 com teste.

---

- [ ] T-08 — Preço na Admin.Web

**Objetivo:** Curador decide preço com contexto.

**Entradas:** T-06; telas de aprovação da 2.1

**Passos:**
1. Detalhe do item `pricing`: vigente, proposto, variação, motivo e quantidade agrupada.
2. Detalhe da divergência: valor, fonte e hora de cada lado, desvio; confirmar o vigente ou usar a outra fonte até uma data.
3. Propor `PriceSelectionPolicy` e `PriceThresholds`.
4. Vitest.

**Saída:** Critérios 2.3 e 4.5 executados pela Web no compose.

---

## Grupo 4 — Fechamento

- [ ] T-09 — Observabilidade, roteiro e critérios de saída

**Objetivo:** Fechar a fase.

**Entradas:** `requirements.md` §6; `ops/grafana/`; README; `docs/spec/`

**Passos:**
1. Métricas: observações por fonte, suspeitos por motivo, vigentes defasados e indisponíveis, sem política, divergências abertas por nível. Painel e alerta.
2. Roteiro do README com a fonte sintética.
3. Testes dos critérios sem cobertura; `docs/spec/`, checklist e roadmap.

**Saída:** Suíte completa verde; roteiro executado do zero.
