# Tasks — Fase 2.1 (esteira de enriquecimento)

Ordem sequencial. Cada tarefa termina com build + testes verdes. Um commit pequeno por task, só quando o usuário pedir.

**Pré-requisito:** `fase-2.0-base-pre-producao` T-05. Se não estiver concluída, avise e pare.

**Contrato e tabela:** altere a `v1` e a `V001` no lugar (`AGENTS.md`, "Antes da produção").

**Como executar:** `./scripts/task.sh fase-2.1-esteira-enriquecimento T-NN` — extrai só o bloco. Não abra este arquivo inteiro.

| Grupo | Foco | Tasks |
|------|------|-------|
| 1 | Base sem fonte fixa | T-01 → T-04 |
| 2 | Contratos e configuração | T-05 → T-06 |
| 3 | Entrada e identidade | T-07 → T-08 |
| 4 | Esteira e aprovação | T-09 → T-12 |
| 5 | Consulta e Web | T-13 → T-14 |
| 6 | Fechamento | T-15 → T-16 |

---

## Grupo 1 — Base sem fonte fixa

- [x] T-01 — Lote com erro não trava a fila

**Objetivo:** Isolar a falha de um lote no Normalizer.

**Entradas:** `requirements.md` §2; `design.md` (decisão 6); `NormalizerPump`, `NormalizerInbox`, `CandidateProcessor`

**Passos:**
1. Teste que reproduz o travamento: lote de formato desconhecido entre dois bons.
2. Tabela `normalizer_attempt`, espera crescente e quarentena depois do limite.
3. Erro de um item recusa só o item, com motivo no resumo.
4. Comando `normalizer retry --batch` e métrica de lotes em repetição e em quarentena.

**Saída:** Critério 2.2 verde.

---

- [x] T-02 — Registro de mapeadores por formato

**Objetivo:** Normalizer e `reproject` sem `switch` de formato.

**Entradas:** `design.md` (decisões 1 e 4); `IInstrumentMapper`, `InoaMapper`, `NelogicaMapper`, `Reprojector`, `CadastralHasher`

**Passos:**
1. `IInstrumentMapper` devolve `MappingResult`; os dois mapeadores implementam. Remover `Prices` do `InstrumentClaimSet`.
2. `MapperRegistry` com erro para formato repetido.
3. `ICadastralFingerprint` opcional no lugar do `CadastralHasher` por fonte.
4. Normalizer e Master usam o registro. O `reproject` mantém o "hoje" na data do lote.
5. Atualizar `05-contrato-net.md`.

**Saída:** Testes da Fase 1 verdes sem mudança de comportamento.

---

- [x] T-03 — Perfis de fonte dinâmicos

**Objetivo:** Fonte nova só com perfil no Registry.

**Entradas:** `requirements.md` §1; `design.md` (decisões 2, 3 e 5); Registry.Client; `SlaJob`; `ReprojectCommand`

**Passos:**
1. `IRegistryCollection<T>` com carga, cópia local e atualização por evento.
2. `AliasTypes` opcional no `SourceProfile`, com o padrão por `CanCreateInstruments` no Domain. Testes sem o campo, com lista preenchida e com lista vazia.
3. Normalizer, Quality e `reproject` buscam o perfil pelo `SourceId`.
4. Teste: perfil aprovado com o host no ar.

**Saída:** Critérios 1.4 de perfil novo e de aliases verdes.

---

- [x] T-04 — Entrada por configuração e teste de arquitetura

**Objetivo:** Nenhum host cita fonte pelo nome.

**Entradas:** `requirements.md` 1.1; `design.md` (decisão 4); `LandingServiceCollectionExtensions`; `RetentionPolicy`; `docker-compose.yml`

**Passos:**
1. `FileInstrumentSource` único, configurado por `Landing:Sources`; compose e README ajustados.
2. Retenção padrão para fonte sem entrada própria.
3. Teste de arquitetura do critério 1.4.

**Saída:** Critérios 1.4 verdes.

---

## Grupo 2 — Contratos e configuração

- [x] T-05 — Contratos, tópicos e formato canônico

**Objetivo:** O contrato único de entrada e os eventos da esteira.

**Entradas:** `requirements.md` §3; `design.md` (decisões 7, 16 e 22); `docs/spec/09-eventos.md`

**Passos:**
1. Records e `.avsc` de `EnrichmentSubmission`, `enrichment.received`, `enrichment.applied` e `enrichment.rejected`; tópicos no init do compose.
2. Categorias `EnrichmentApproval` e `PendingReference` e campos opcionais nos `dq.*`, na própria `v1` ("Antes da produção", no `AGENTS.md`).
3. Mapeador do formato `enrichment.v1+json`.
4. Escolher a biblioteca de JSON Schema (licença e manutenção) e registrar a escolha no design.
5. Round-trip.

**Saída:** Contratos prontos e compatíveis.

---

- [x] T-06 — Tipos, políticas e decisão no Domain

**Objetivo:** Configuração e regra de decisão puras.

**Entradas:** `requirements.md` §4; `design.md` (decisões 9 a 14); `ScopeDecider`; tipos do Registry

**Passos:**
1. `EnrichmentType` e `EnrichmentPolicy` no Domain e no Registry (validação de conteúdo, constraint de tipo, eventos e carga nos hosts).
2. `SourceTarget.EnrichmentTypes` e a decisão por tipo; alvo sem o campo não libera enriquecimento.
3. `EnrichmentDecider` e transições de estado.
4. Teste de cada célula da tabela 4.2, dos modos, da precedência e da falta de regra (`Manual`).

**Saída:** Regras testadas; configuração carregada pelos hosts.

---

## Grupo 3 — Entrada e identidade

- [x] T-07 — Enriquecimento no Landing e no Normalizer

**Objetivo:** Item de enriquecimento chega ao tópico interno sem fingir ser cadastro.

**Entradas:** T-02, T-05, T-06; `design.md` (decisões 7, 8 e 20)

**Passos:**
1. `KafkaInstrumentSource` no Landing, que confirma o offset só depois de gravar.
2. Normalizer separa claims e enriquecimento; `Off` descarta com motivo e métrica.
3. Resolução de referência sem classe e sem criação.
4. Publicação em `im.enrichment.received.v1` pela `normalizer_outbox`.
5. Testes: item só com ticker; ISIN ambíguo; tipo sem alvo.

**Saída:** Critério 3.5 (item só com ticker) verde.

---

- [x] T-08 — Referência pendente que se resolve

**Objetivo:** Dado que chega antes do instrumento não se perde.

**Entradas:** T-07; `requirements.md` §5; `design.md` (decisão 19); `IdentityStore`

**Passos:**
1. Novas colunas de `pending_references`.
2. Uma pendência por chave; a nova substitui a anterior.
3. Alias novo marca pendências e o worker republica, para enriquecimento e candidate.
4. Expiração com `TimeProvider` e issue `PendingReference`; descarte pela curadoria.

**Saída:** Critérios 5.3 verdes.

---

## Grupo 4 — Esteira e aprovação

- [x] T-09 — Host Enrichment

**Objetivo:** Validar, decidir e aplicar.

**Entradas:** T-06, T-07; `requirements.md` §4; `design.md` (decisões 11 a 15, 17 e 18)

**Passos:**
1. `Sdk.Enrichers` com `IEnrichmentHandler` e o handler genérico.
2. Host com as tabelas da decisão 17, consumo idempotente, outbox, health check e telemetria.
3. Schema, handler, política e aplicação na mesma transação.
4. Conteúdo repetido (aplicado e recusado), ordem, `Close` e Shadow.

**Saída:** Item `Automatic` aplicado e gravado em `enrichment_read`.

---

- [x] T-10 — Aprovação pela Quality

**Objetivo:** Item em aprovação tem dono, prazo e decisão aplicada.

**Entradas:** T-09; `design.md` (decisão 16); `IssueWorkflow`, `IssueStore`

**Passos:**
1. Issue `EnrichmentApproval` com o SLA pela criticidade do tipo.
2. API de aprovar e recusar, com id do item visto e seleção em lote (resultado por item).
3. Enrichment aplica `dq.resolved`, com conferência do item.
4. Testes: aprovar, recusar, substituir (`409`) e reentrega do evento.

**Saída:** Critérios 4.7 verdes.

---

- [x] T-11 — Séries em aprovação

**Objetivo:** Fonte frequente não gera uma issue por observação nem atropela o curador.

**Entradas:** T-10; `design.md` (decisão 13)

**Passos:**
1. Agrupar suspeitos na aprovação aberta, com contagem.
2. Revalidar em ordem depois de aprovar; equivalência e prazo depois de recusar.
3. Testes com um tipo `Series` de teste.

**Saída:** Uma issue por chave, decidível com a fonte ainda enviando.

---

- [x] T-12 — Destino Claims

**Objetivo:** Campo cadastral de outra fonte passa pela aprovação.

**Entradas:** T-10; `requirements.md` §6; `design.md` (decisão 21); `docs/spec/04-survivorship.md`

**Passos:**
1. Claim `Active` de fonte que não cria instrumento vira `instrumentAttributes`; `Shadow` segue como hoje.
2. Aplicação publica `instrument.candidate` com fonte e data originais.
3. Integração com fonte sintética e `FieldPolicySet` que a inclui no `SourceOrder` de `issuer.cnpj`.

**Saída:** Critério 6.2 verde.

---

## Grupo 5 — Consulta e Web

- [x] T-13 — `include=` na Query API

**Objetivo:** Consultar o instrumento com seus enriquecimentos.

**Entradas:** T-09; `requirements.md` 7.3; `InstrumentEndpoints`, `InstrumentReadStore`

**Passos:**
1. `include=` por id e por alias, com `enrichments.<tipo>` na resposta (fonte, `observedAt`, versão e conteúdo).
2. `400` para tipo não registrado; audiência não autorizada recebe sem o tipo.
3. Os dois formatos de `fields` continuam iguais. Coleção `.http` atualizada.

**Saída:** Requisito 7.3 com teste.

---

- [x] T-14 — Admin.Web

**Objetivo:** Aprovar e configurar sem chamar a API à mão.

**Entradas:** T-06, T-10; `requirements.md` 7.1 e 7.2; `src/InstrumentManager.Admin.Web/src/curation` e `registry`

**Passos:**
1. Fila com as categorias novas; detalhe com motivos e diferença para o atual; aprovar, recusar e seleção em lote.
2. Criar perfil de fonte; propor `EnrichmentType` (schema em JSON) e `EnrichmentPolicy`.
3. Aviso ao receber `409`, com recarga do item.
4. Vitest.

**Saída:** Fluxo de aprovação completo no compose.

---

## Grupo 6 — Fechamento

- [x] T-15 — Observabilidade, compose e roteiro

**Objetivo:** Rodar e observar a esteira localmente.

**Entradas:** `requirements.md` §8; `ops/`; README da solução

**Passos:**
1. Métricas, painel e alertas do §8; trace do Landing à aplicação.
2. Enrichment no compose; fixtures sintéticos em `samples/synthetic/`.
3. Roteiro: tipo e fonte fictícios só com Registry, aprovação, troca para `Automatic`.

**Saída:** Roteiro executado do zero (`down -v` + `up`).

---

- [x] T-16 — Critérios de saída e docs/spec

**Objetivo:** Validar o §8 e fechar a documentação.

**Entradas:** `requirements.md` §8; `docs/spec/`

**Passos:**
1. Teste ponta a ponta por critério ainda sem cobertura.
2. Atualizar `docs/spec/`, `14-checklist.md` e o status no roadmap.

**Saída:** Suíte completa verde; docs coerentes com o código.
