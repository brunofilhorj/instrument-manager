# Tasks — Fase 0 (Inoa)

Ordem sequencial. Cada tarefa termina com build + testes verdes. Um commit pequeno por task, só quando o usuário pedir.

**Como executar:** `./scripts/task.sh fase-0-inoa T-NN` — extrai só o bloco. Não abra este arquivo inteiro.

| Fase | Foco | Tasks |
|------|------|-------|
| 1 | Estrutura e Contracts | T-01 → T-04 |
| 2 | Domain: modelo e survivorship | T-05 → T-09 |
| 3 | Identidade | T-10 → T-13 |
| 4 | InoaMapper | T-14 → T-18 |
| 5 | Landing e pipeline de entrada | T-19 → T-22 |
| 6 | Master | T-23 → T-28 |
| 7 | Query API | T-29 → T-31 |
| 8 | Fechamento | T-32 → T-34 |
| 9 | Samples pendentes (contínuo) | T-35 → T-37 |

---

## Fase 1 — Estrutura e Contracts

- [x] T-01 — Criar a solução .NET 10 e os projetos da Fase 0

**Objetivo:** Scaffold compilável com nullable habilitado.

**Entradas:** `AGENTS.md` (estrutura alvo / Fase 0), `design.md` (Estrutura da solução)

**Passos:**
1. Criar a solução com `InstrumentManager.Contracts`, `Domain`, `Sources`, hosts `Landing`, `Normalizer`, `Master`, `Query.Api`.
2. Projetos de teste: `Domain.Tests`, `Sources.Tests`, `Integration.Tests` (xUnit).
3. Nullable enable; referências projeto-a-projeto coerentes com o design.

**Saída:** `dotnet build` da solução conclui sem erros.

---

- [x] T-02 — Eventos, envelope e tópicos em Contracts

**Objetivo:** Contratos de eventos da Fase 0.

**Entradas:** `docs/spec/09-eventos.md`, `requirements.md` (§1), `design.md` (Fluxo)

**Passos:**
1. Definir `EventEnvelope<T>`, `FieldChange` e os eventos: `RawReceived`, `RawStored`, `InstrumentCandidate`, `InstrumentCreated`, `InstrumentUpdated`, `InstrumentStatusChanged`, `DqConflictDetected`, `DqResolved`.
2. Constantes dos tópicos `im.*.v1`.

**Saída:** Tipos públicos compilam; nomes alinhados ao catálogo do spec 09.

---

- [x] T-03 — Semente de FieldPolicy em Contracts

**Objetivo:** Política versionada (semente do Registry) para o survivorship.

**Entradas:** `docs/spec/04-survivorship.md` (campos críticos e grupos), `design.md` (decisão 10)

**Passos:**
1. JSON versionado com `FieldPolicy` por classe.
2. Incluir campos críticos do spec 04 e grupos (indexer/indexPercent/fixedRate; lotSize/tickSize).

**Saída:** Política carregável; round-trip coberto em T-04.

---

- [x] T-04 — Testes de serialização do envelope e da política

**Objetivo:** Garantir round-trip dos contratos.

**Entradas:** Artefatos de T-02 e T-03

**Passos:**
1. Testes de serialização/`System.Text.Json` do envelope.
2. Round-trip da semente de política.

**Saída:** Testes verdes.

---

## Fase 2 — Domain: modelo e survivorship

- [x] T-05 — Records canônicos do Domain

**Objetivo:** Modelo canônico sem I/O.

**Entradas:** `docs/spec/02-modelo.md`, `requirements.md` (§1), `design.md` (Domain)

**Passos:**
1. Records: `Instrument`, `Security`, `ClaimRecord`, `ResolvedField`, `NormalizedIdentifier`, `InstrumentKind`.
2. Extensões por Kind (renda variável, renda fixa, fundos) como JSON tipado versionado.

**Saída:** Projeto Domain compila; records imutáveis/igualdade testável.

---

- [x] T-06 — SurvivorshipEngine (puro)

**Objetivo:** Engine determinística dos 8 passos.

**Entradas:** `docs/spec/04-survivorship.md`, `requirements.md` (§2), `design.md` (Domain)

**Passos:**
1. Implementar elegibilidade, frescor, normalização com tolerância, concordância, override manual.
2. Divergência Normal/Low; Held/Pending em Critical; gravação condicional; grupos de campos.

**Saída:** API pura `ISurvivorshipEngine.Resolve`; testes em T-08.

---

- [x] T-07 — Mutability ImmutableAfterIssue

**Objetivo:** Termos de renda fixa imutáveis após emissão.

**Entradas:** `docs/spec/04-survivorship.md`, `requirements.md` (§2.2)

**Passos:**
1. Suportar `Mutability.Mutable` e `ImmutableAfterIssue` no engine/política.
2. Rejeitar ou Held alteração de termo após emissão conforme o spec.

**Saída:** Comportamento coberto pelos casos de CDB em T-08 / T-27.

---

- [x] T-08 — Testes parametrizados dos 13 casos de survivorship

**Objetivo:** Aceite do engine.

**Entradas:** `docs/spec/04-survivorship.md` (tabela Casos de teste)

**Passos:**
1. Testes xUnit parametrizados para os 13 casos (ENBR/CDB, tolerância 10,5000 vs 10,50001, reprocessamento sem evento, claim retroativo).

**Saída:** 13/13 verdes.

---

- [x] T-09 — KindResolver

**Objetivo:** Kind por regra, não só pela categoria da fonte.

**Entradas:** `docs/spec/07-fonte-inoa.md` (achado 6), `design.md` (decisão 8)

**Passos:**
1. Resolver por cfiCode + consolidatedAssetCode + instrumentCategory; conflito → quarentena/sinal.
2. Teste IDKAETF11 (categoria Debt, cfiCode de fundo → ETF).

**Saída:** Função pura com teste do IDKAETF11.

---

## Fase 3 — Identidade

- [x] T-10 — Modelos e DDL de Instrument_Aliases

**Objetivo:** Persistência de aliases com unicidade parcial.

**Entradas:** `docs/spec/03-identidade.md`, `requirements.md` (§3), `design.md` (decisão 5)

**Passos:**
1. Modelos + migração PostgreSQL (Testcontainers nos testes).
2. Índice único parcial (id_type, id_value) com valid_to nulo; (id_type, source_system, id_value) por fonte; ISIN fora da unicidade.

**Saída:** Schema aplicável; índices conferidos em teste.

---

- [x] T-11 — AliasCascadeResolver (Domain, puro)

**Objetivo:** Cascata de matching por classe.

**Entradas:** `docs/spec/03-identidade.md`, `design.md` (Domain)

**Passos:**
1. Cascata: linha (B3_SECURITY_ID, CETIP, …) → ISIN desambiguado → TICKER → SYNTHETIC_HASH.
2. ENBR3/ENBR3F pelo B3_SECURITY_ID com ISIN compartilhado no Security.

**Saída:** Resolver puro com testes unitários (fixtures ENBR quando disponíveis).

---

- [x] T-12 — Identity Resolution no Normalizer

**Objetivo:** Upsert serializado e criação só por fonte de cadastro.

**Entradas:** `docs/spec/03-identidade.md`, `design.md` (decisões 3–4, Normalizer host)

**Passos:**
1. Módulo no host Normalizer: UUID v7, upsert no índice único.
2. `CanCreateInstruments` para Inoa; conflito → `Quarantine`.

**Saída:** Criação/conflito exercitados em T-13.

---

- [x] T-13 — Testes de integração de identidade

**Objetivo:** Aceite da resolução.

**Entradas:** `requirements.md` (§3.5), `design.md` (Fixtures pendentes), `samples/inoa/`

**Passos:**
1. ENBR3/ENBR3F (sample ENBR3 pendente — marcar skip até chegar), reingestão sem duplicar, conflito em quarentena, CDB por CETIP.

**Saída:** Testes verdes ou skip explícito só onde o sample falta.

---

## Fase 4 — InoaMapper

- [x] T-14 — IInstrumentSource / IInstrumentMapper e adaptadores Inoa

**Objetivo:** Anticorrupção na entrada.

**Entradas:** `docs/spec/05-contrato-net.md`, `design.md` (decisão 1, Sources)

**Passos:**
1. Contratos no `Sources`.
2. `InoaFileSource` (diretório) e `InoaKafkaSource` (esqueleto compilável).

**Saída:** Interfaces e adaptadores compilam.

---

- [x] T-15 — InoaNormalizer (puro)

**Objetivo:** Normalização de tipos e sentinelas.

**Entradas:** `docs/spec/07-fonte-inoa.md` (sentinelas, achado 9), `AGENTS.md` (regras de código)

**Passos:**
1. `DateOnly` sem fuso; sentinelas Unset/0/9999-12-31/2999-12-31/1753-01-01; `hasIssueDate`/`hasMaturityDate`.
2. CNPJ 14 dígitos + DV; texto/país; excluir `author`/`lastEditor`/e-mails e campos diários do hash cadastral.

**Saída:** Funções puras cobertas por testes unitários.

---

- [x] T-16 — InoaMapper equities e CDB

**Objetivo:** Claims por caminho para o escopo da fase.

**Entradas:** `docs/spec/07-fonte-inoa.md`, `requirements.md` (§4), `samples/inoa/`

**Passos:**
1. Mapper para equities (units/BDRs pela estrutura) e CDB.
2. Claims por caminho e `normalizedIssuer`.

**Saída:** Mapper puro; testes em T-17.

---

- [x] T-17 — Testes do mapper com fixtures

**Objetivo:** Aceite com samples reais.

**Entradas:** `samples/inoa/` (`equities`/ENBR3F, `cdb-cdbr260086u`, `debts-etf-idkaetf11`), `design.md` (Fixtures pendentes)

**Passos:**
1. ENBR3F (claims/sentinelas), CDBR260086U (fixedIncome.*, emissor, alias CETIP), IDKAETF11 (Kind ETF).
2. FII/unit/BDR/ENBR3/segundo CDB: acrescentar quando samples chegarem (T-35–T-37).

**Saída:** Testes verdes para fixtures existentes.

---

- [x] T-18 — Guarda de escopo da fase

**Objetivo:** Ignorar Kind fora do escopo com motivo.

**Entradas:** `requirements.md` (visão / fora de escopo), `samples/inoa/funds.json`, `design.md` (Riscos)

**Passos:**
1. Payload fora do escopo (fundo de balcão, derivativo) ignorado com motivo registrado.
2. Teste com `funds.json`.

**Saída:** Teste verde; motivo observável.

---

## Fase 5 — Landing e pipeline de entrada

- [x] T-19 — IRawStorage e Raw_Batches

**Objetivo:** Armazenamento imutável do raw.

**Entradas:** `design.md` (decisão 2), `docs/spec/05-contrato-net.md`

**Passos:**
1. `IRawStorage` + `LocalDiskRawStorage`; abstração S3.
2. Tabela `Raw_Batches` (hash, formato, fonte, BatchId).

**Saída:** Gravação por hash; metadados persistidos.

---

- [x] T-20 — Host Landing

**Objetivo:** raw.received → grava → raw.stored.

**Entradas:** `docs/spec/09-eventos.md`, `design.md` (Fluxo)

**Passos:**
1. Receber `raw.received`, gravar imutável, emitir `raw.stored` (URI, hash).
2. Ack só após gravação durável.

**Saída:** Host fino; evento `raw.stored` emitido.

---

- [x] T-21 — Normalizer consome raw.stored

**Objetivo:** candidate a partir do raw.

**Entradas:** `design.md` (Fluxo, Normalizer), artefatos T-14–T-16 e T-12

**Passos:**
1. Em dev: fila em memória ou inbox PostgreSQL.
2. Mapper + identidade → `instrument.candidate`.

**Saída:** Candidate publicado com claims e InstrumentId ou pendência.

---

- [x] T-22 — Teste de idempotência da ingestão

**Objetivo:** Mesmo arquivo 3× sem duplicatas.

**Entradas:** `requirements.md` (critérios de identidade/idempotência), fixtures Inoa

**Passos:**
1. Ingerir o mesmo arquivo três vezes; zero duplicatas de claims/instrumentos.

**Saída:** Teste de integração verde.

---

## Fase 6 — Master

- [x] T-23 — Schema de escrita do Master

**Objetivo:** Tabelas de claims, resolved e outbox.

**Entradas:** `docs/spec/02-modelo.md`, `design.md` (decisões 5–6)

**Passos:**
1. `Claim` append-only, `ResolvedField` (dois relógios), `Outbox`, `Instrument`/`Security` de escrita.

**Saída:** Migrações aplicáveis.

---

- [x] T-24 — Consumo de instrument.candidate

**Objetivo:** Claims → survivorship → outbox na mesma transação.

**Entradas:** `docs/spec/04-survivorship.md`, `docs/spec/09-eventos.md`, `design.md` (Master host)

**Passos:**
1. Persistir claims; chamar `ISurvivorshipEngine` por campo; persistir resultados; outbox atômico.

**Saída:** Transação única dado+evento.

---

- [x] T-25 — Pending e Held

**Objetivo:** Hold em vez de valor duvidoso.

**Entradas:** `docs/spec/04-survivorship.md`, `AGENTS.md` (princípio Hold), `requirements.md` (§2)

**Passos:**
1. Pending: instrumento novo com conflito crítico, sem `instrument.created` de publicação.
2. Held: grupos, valor mantido, `dq.conflict-detected`.

**Saída:** Comportamento coberto em T-27.

---

- [x] T-26 — Worker de publicação do outbox

**Objetivo:** Publicar outbox (Kafka opcional em dev).

**Entradas:** `docs/spec/09-eventos.md`, `design.md` (decisão 6)

**Passos:**
1. Worker que publica; em dev, log estruturado como canal mínimo se Kafka estiver off.

**Saída:** Outbox drenado; idempotência por EventId respeitada no contrato.

---

- [x] T-27 — Testes de integração do Master

**Objetivo:** Aceite Held e reprocessamento.

**Entradas:** `requirements.md`, fixtures CDB

**Passos:**
1. CDB publicado; segunda fonte 112% vs 110% vigente → Held; reprocessamento sem novos ResolvedField/eventos.

**Saída:** Testes verdes.

---

- [x] T-28 — CLI de reprojeção batch

**Objetivo:** Recalcular survivorship a partir do Landing.

**Entradas:** `design.md` (decisão 10)

**Passos:**
1. Comando CLI por instrumento (ou lote) recalculando survivorship sem inventar claims.

**Saída:** Reprojeção idempotente documentada no help do comando.

---

## Fase 7 — Query API

- [x] T-29 — Tabela Instrument_Read

**Objetivo:** Modelo de leitura separado.

**Entradas:** `design.md` (decisão 7, Query host), `docs/spec/02-modelo.md`

**Passos:**
1. `Instrument_Read` + aliases; atualização na mesma transação do Master.

**Saída:** Projeção atualizada com o outbox.

---

- [x] T-30 — Endpoints GET por id e por alias

**Objetivo:** Consulta pública da Fase 0.

**Entradas:** `requirements.md` (Query), `design.md` (Query host)

**Passos:**
1. `GET /instruments/{instrumentId}` e `GET /instruments/by-alias` (idType, idValue, asOf opcional).
2. Incluir version e marcadores Pending/Held.

**Saída:** Endpoints respondem conforme contrato.

---

- [x] T-31 — Testes da Query API

**Objetivo:** Aceite de consulta e histórico.

**Entradas:** fixtures CDB/ENBR, `requirements.md`

**Passos:**
1. Alias CETIP CDBR260086U; ISIN BRENBRACNOR2 → ENBR3 e ENBR3F (quando sample ENBR3 existir); asOf histórico distingue visões.

**Saída:** Testes verdes (skip só onde fixture pendente).

---

## Fase 8 — Fechamento

- [x] T-32 — Critérios de saída ponta a ponta

**Objetivo:** Validar AGENTS.md Fase 0 com fixtures.

**Entradas:** `AGENTS.md` (Fase 0 / critérios de saída), `samples/inoa/`

**Passos:**
1. Pipeline com `equities.json`, `cdb-cdbr260086u.json`, `debts-etf-idkaetf11.json` no escopo; `funds.json` fora, ignorado com motivo.

**Saída:** Critérios de saída atendidos ou gaps listados.

---

- [x] T-33 — Atualizar docs/spec com decisões da Fase 0

**Objetivo:** Fechar aberturas e registrar descobertas.

**Entradas:** `docs/spec/07-fonte-inoa.md`, `docs/spec/13-decisoes-adrs.md`

**Passos:**
1. Fechar aberturas do spec 07 que a implementação resolveu; ADRs novos em `13-decisoes-adrs.md`.

**Saída:** Specs alinhadas ao código entregue.

---

- [x] T-34 — Suíte completa e README local

**Objetivo:** Build/test documentados.

**Entradas:** solução e testes existentes

**Passos:**
1. Rodar unit + integração.
2. Documentar execução local no README da solução.

**Saída:** Suíte verde; README com passos mínimos.

---

## Fase 9 — Samples pendentes (contínuo)

- [x] T-35 — Sample ENBR3: fechar teste da dupla

**Objetivo:** Duas linhas, mesmo ISIN, Security único.

**Entradas:** `samples/synthetic/equity-enbr3.json` (simulado a partir da ENBR3F, por decisão de 2026-12-25), `docs/spec/03-identidade.md`

**Passos:**
1. Completar teste de identidade ENBR3/ENBR3F; remover skips de T-13/T-31.

**Saída:** Dupla coberta sem skip.

---

- [ ] T-36 — Samples unit, BDR e FII no mapper

**Objetivo:** Testes por classe quando fixtures existirem.

**Entradas:** samples unit/BDR/FII, `docs/spec/07-fonte-inoa.md`

**Passos:**
1. Testes de mapper (shareClass, cnpj/taxas do fundo conforme a classe).

**Saída:** Cobertura por classe adicionada.

---

- [ ] T-37 — Segundo CDB (pré-fixado ou CDI + spread)

**Objetivo:** Três formas da taxa e Held em termo imutável.

**Entradas:** segundo sample CDB, `docs/spec/04-survivorship.md`

**Passos:**
1. Testar indexer + indexPercent + fixedRate; Held com segunda fonte em termo imutável.

**Saída:** Casos de taxa estruturada verdes.

---

## Fase 10 — Execução local ponta a ponta

- [x] T-38 — Candidate inbox no PostgreSQL

**Objetivo:** Ligar Normalizer e Master entre processos sem broker.

**Entradas:** ADR "Candidate por inbox no PostgreSQL na Fase 0", `docs/spec/09-eventos.md` (`instrument.candidate`), `NormalizerInbox` (padrão já usado com `raw_batches`)

**Passos:**
1. Migração da `candidate_inbox`: `event_id` (PK), `correlation_id`, `subject`, `envelope` (jsonb), `enqueued_at`, `processed_at` (nulo até o Master aplicar). Índice parcial em `enqueued_at WHERE processed_at IS NULL`.
2. `event_id` determinístico: UUID v5 (ou hash) de `batch_id` + subject. O replay do mesmo lote gera o mesmo id.
3. `ICandidatePublisher` no Normalizer grava na inbox (`ON CONFLICT (event_id) DO NOTHING`). A `CandidateChannel` continua como opção dos testes em memória.
4. Coluna `batch_id` no `claim` (migração nova do Master), preenchida com o `correlation_id` do candidate. Liga cada claim ao lote do Landing e dispensa a inbox como trilha de auditoria.
5. Limpeza: um job no Master apaga os itens com `processed_at` mais antigo que `Master:CandidateInbox:RetentionDays`. Padrão no código: 7 dias. Valor `0` desliga a limpeza.
6. O Master lê os itens com `processed_at` nulo, em ordem de `enqueued_at`, aplica com o `CandidateApplier` e marca `processed_at`. Usar `FOR UPDATE SKIP LOCKED` para permitir mais de uma réplica.
7. Candidate sem `InstrumentId` (pendência de fonte de preço) é marcado como processado sem aplicar: a pendência já fica em `pending_references`.
8. Falha ao aplicar: não marca o item, registra o erro e tenta de novo no ciclo seguinte. Não bloqueia os demais.
9. Teste de integração com dois hosts separados (Normalizer e Master) sobre o mesmo banco: lote do CDB no Landing → consolidado na Query API. Teste de reentrega: o mesmo lote normalizado duas vezes gera um único item na inbox e nenhum `ResolvedField` ou evento a mais. Teste da limpeza com `TimeProvider` fixo.
10. Atualizar o README da solução: o trecho sobre a fila em memória passa a descrever a inbox e a configuração de retenção.

**Saída:** Normalizer e Master em processos separados produzem o mesmo consolidado do teste da T-32.

---

- [x] T-39 — Entrada por diretório e compose local

**Objetivo:** Subir a Fase 0 inteira localmente e alimentá-la com os samples.

**Entradas:** T-38, `InoaFileSource`, `requirements.md` 5.1, README da solução (T-34)

**Passos:**
1. O host do Landing ganha um leitor de diretório (`InoaFileSource`) que publica `raw.received` na `RawReceivedInbox`. Hoje nenhum host alimenta essa fila fora dos testes.
2. `docker-compose.yml` com PostgreSQL, Landing, Normalizer, Master e Query API, e um volume para o diretório de entrada.
3. README: copiar `samples/inoa/cdb-cdbr260086u.json` para o diretório e consultar `/instruments/by-alias?idType=CETIP_CODE&idValue=CDBR260086U`.

**Saída:** `docker compose up` e um sample no diretório bastam para consultar o instrumento na Query API.
