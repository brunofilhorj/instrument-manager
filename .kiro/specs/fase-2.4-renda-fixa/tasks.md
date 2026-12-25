# Tasks — Fase 2.4 (renda fixa: balcão e Tesouro)

Ordem sequencial. Cada tarefa termina com build + testes verdes. Um commit pequeno por task, só quando o usuário pedir.

**Pré-requisito:** Fase 2.1 concluída.

**Como executar:** `./scripts/task.sh fase-2.4-renda-fixa T-NN` — extrai só o bloco. Não abra este arquivo inteiro.

| Grupo | Foco | Tasks |
|------|------|-------|
| 1 | Classe | T-01 → T-02 |
| 2 | Identidade e taxa | T-03 → T-04 |
| 3 | Fechamento | T-05 |

---

## Grupo 1 — Classe

- [x] T-01 — Classes novas no Domain, na política e na Web

**Objetivo:** O sistema aceita as classes, ainda sem fonte que as produza.

**Entradas:** `requirements.md` §1.1 e §4; `design.md` (decisões 1, 2, 7, 8 e 9); `InstrumentKind`, `FixedIncomeExtension`, `AliasCascadeResolver`, `RegistryDefaults`, `field-policy.v1.json`, `Admin.Web/src/registry/profile.ts`

**Passos:**
1. Enum, `InstrumentKinds.IsFixedIncome` e troca das comparações com `CDB`.
2. Cascata, política, perfil padrão e `FixedIncomeType`.
3. Lista da Admin.Web, com o teste que a compara ao enum.

**Saída:** Classes novas aceitas em política, perfil e filtro; CDB sem mudança.

---

- [x] T-02 — Classe pelo `type`

**Objetivo:** `Debt` deixa de virar CDB por padrão.

**Entradas:** T-01; `requirements.md` §1; `design.md` (decisões 3 e 4); `KindResolver`, `InoaMapper`, `InoaFields`; `samples/inoa/2026-12-24/debts.json`

**Passos:**
1. `KindResolver` com `type` e `ipnCategory`, e as três saídas.
2. `InoaMapper`: recusa com motivo, quarentena na contradição e `fixedIncome.type` da tabela.
3. Testes com `debts.json` e LCI sintética.

**Saída:** Critérios 1.6 verdes.

---

## Grupo 2 — Identidade e taxa

- [ ] T-03 — Identidade do Tesouro

**Objetivo:** Um instrumento por vencimento.

**Entradas:** T-02; `requirements.md` §2; `design.md` (decisões 5 e 6); `InoaFields`, `InoaMapper.Identifiers`, `IdentifierTypes`

**Passos:**
1. Código SELIC composto no Domain e uso no mapeador.
2. `codeInClearing` sem virar `CETIP_CODE` quando o `exchange` é SELC.
3. Teste de integração com as duas NTN-B, nas duas ordens e com reenvio.

**Saída:** Critérios 2.4 verdes.

---

- [ ] T-04 — Taxa e contagem de dias

**Objetivo:** Prefixado e base 360 corretos.

**Entradas:** T-02; `requirements.md` §3; `InoaMapper` (`KnownIndexer`, `Accrual`, `AddFixedIncome`)

**Passos:**
1. Tradução de `Prefixed` e `PREFIXADO`; sem percentual em `PRE`.
2. `Actual360` como dias corridos, base 360.
3. Testes dos quatro títulos do critério 3.6 e de `Held` em debênture emitida.

**Saída:** Critérios 3.6 e 4.4 verdes.

---

## Grupo 3 — Fechamento

- [ ] T-05 — Roteiro, documentação e critérios de saída

**Objetivo:** Provar de ponta a ponta.

**Entradas:** `requirements.md` §5; README; `docs/spec/02-modelo.md`, `03-identidade.md`, `07-fonte-inoa.md`, `12-fluxo-e-roadmap.md`

**Passos:**
1. `02-modelo.md` (classes e tipos), `03-identidade.md` (SELIC com vencimento) e `07-fonte-inoa.md` (tabela de `type`, taxa e o que é recusado); roadmap.
2. Passo no roteiro do README com `debts.json`.
3. **Pedir confirmação antes de zerar os volumes.** Subir, executar o roteiro e conferir o resumo do lote.

**Saída:** Suíte completa verde; roteiro executado do zero.
