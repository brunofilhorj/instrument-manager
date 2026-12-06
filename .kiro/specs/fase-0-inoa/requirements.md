# Fase 0 — Esqueleto ponta a ponta (Inoa)

## Visão geral

- **O quê:** pipeline mínimo ponta a ponta — ingestão do Inoa, landing, normalização, resolução de identidade, consolidação por survivorship e consulta — para ações, units, BDRs, FIIs, ETFs e CDB.
- **Por quê:** validar o desenho dos docs/spec (modelo, identidade, survivorship, fonte Inoa) com código real e dados reais, antes de escalar fontes e classes.
- **Fonte:** Inoa (única fonte de cadastro, modo Active). Nelogica fica fora do escopo da Fase 0.
- **Fora do escopo:** preço/PriceObservation, facetas (analytics, estratégia, prateleira), corporate actions, renda fixa além de CDB, derivativos, Admin.Web, Distribution, recálculo por mudança de política em produção.

## Requisitos

### 1. Tipos canônicos e eventos (Contracts + Domain)

1.1. Contracts define os eventos do catálogo usados na Fase 0 (`raw.received`, `raw.stored`, `instrument.candidate`, `instrument.created`, `instrument.updated`, `instrument.status-changed`, `dq.conflict-detected`, `dq.resolved`) com envelope único e `SchemaVersion`.

1.2. Domain define `InstrumentKind` (Equity, BDR, FII, ETF, CDB...), `Instrument`, `Security`, `Claim`, `ResolvedField`, `FieldPolicy`, extensões por Kind (JSON tipado versionado), sem I/O.

1.3. `Claim` carrega `InstrumentId`, `Path`, `Value`, `SourceId`, `ObservedAt`, `RecordedAt`, `Confidence`.

1.4. **Critério de aceite:** o projeto compila com nullable habilitado e as entidades acima têm testes de imutabilidade/igualdade (records).

### 2. Engine de survivorship

2.1. `ISurvivorshipEngine.Resolve` é função pura, determinística, sem I/O, em `InstrumentManager.Domain`.

2.2. Suporta `Criticality`, `SourceOrder`, `MaxAge`, `MinConfidence`, `Tolerance`, `Strategy` (no mínimo PriorityThenFreshness), `Mutability` (Mutable e ImmutableAfterIssue).

2.3. Produz todos os outcomes: Corroborated, Resolved, Overruled, Pending, Held, Stale, Manual.

2.4. Grupos de campos (indexer/indexPercent/fixedRate; lotSize/tickSize) seguram o grupo inteiro.

2.5. **Critério de aceite:** todos os 13 casos de teste de `docs/spec/04-survivorship.md` passam como testes xUnit parametrizados.

### 3. Resolução de identidade

3.1. Tabela `Instrument_Aliases` no PostgreSQL com índice único parcial: (id_type, id_value) com valid_to nulo para tipos globais; (id_type, source_system, id_value) para tipos por fonte; ISIN fora da unicidade.

3.2. Cascata na ordem da classe: identificadores de linha (B3_SECURITY_ID, CETIP_CODE, SELIC_CODE, CVM_CNPJ_SUBCLASS) → ISIN desambiguado por ticker/segmento → TICKER com venue e vigência → SYNTHETIC_HASH.

3.3. `InstrumentId` é UUID v7 (`Guid.CreateVersion7()`), criação serializada por upsert no índice único.

3.4. Conflito (dois identificadores apontando para instrumentos diferentes) vai para quarentena; nada é mesclado sozinho.

3.5. **Critérios de aceite:**
- ENBR3 (securityID A) e ENBR3F (securityID B), mesmo ISIN BRENBRACNOR2, criam dois Instruments ligados ao mesmo Security.
- Ingestão do mesmo payload duas vezes não cria instrumento duplicado.
- Um CDB resolvendo por CETIP_CODE CDBR260086U.
- Conflito injetado em teste gera registro de quarentena, sem merge.

### 4. InoaMapper

4.1. Um mapeador por formato (payload Inoa), função pura, sobre o contrato `IInstrumentSource`/`IInstrumentMapper` do `Sdk.Sources`.

4.2. Cobre ações/units/BDR (equities), FIIs, ETFs e CDB, produzindo claims por caminho (ex.: `equity.lotSize`, `fixedIncome.indexer`).

4.3. Normaliza: datas de calendário para `DateOnly` sem fuso, decimais como `decimal`, identificadores (CNPJ 14 dígitos), texto com espaços, país (BR/BRA).

4.4. Trata sentinelas (Unset, 0, null, 9999-12-31, 2999-12-31, 1753-01-01) como desconhecido; usa `hasIssueDate`/`hasMaturityDate`.

4.5. Não mapeia `author`, `lastEditor` nem e-mails; campos que mudam todo dia (lista do spec 07) ficam fora do hash/claims cadastrais.

4.6. Preço do payload cadastral é ignorado.

4.7. **Critérios de aceite, com fixtures de `samples/inoa/`:**- `equities.json` (ENBR3F): mapeia securityID, ISIN, ticker, shareClass ON, lotSize desconhecido (sentinela 0), setor, especificação normalizada.
- `funds.json` (11222333000144): fundo genérico de balcão, fora do escopo da Fase 0. O pipeline deve ignorá-lo com motivo registrado (Kind fora do escopo da fase), sem criar instrumento.
- `debts-etf-idkaetf11.json` (IDKAETF11): cfiCode de fundo vence instrumentCategory Debt; Kind = ETF, não FixedIncome.
- `cdb-cdbr260086u.json`: produz `fixedIncome.*` conforme o spec 07 (indexer CDI, indexPercent 103.5, emissão 2026-10-28, vencimento 2027-01-29, nominal 1000, CNPJ do emissor 05000005000138) e alias CETIP.

### 5. Ingestão e Landing

5.1. Adaptador de entrada para arquivo (e esqueleto de Kafka) implementando `IInstrumentSource`; payload bruto gravado imutável no Landing (S3/local em dev) com hash.

5.2. `raw.received` → `raw.stored` → `instrument.candidate` na cadeia do catálogo de eventos.

5.3. **Critério de aceite:** reprocessar o mesmo arquivo N vezes a partir do Landing não duplica claims, resolved fields nem instrumentos (idempotência por BatchId/hash).

### 6. Master (claims, consolidação, outbox)

6.1. Persiste claims (append-only), roda o survivorship por campo, grava `ResolvedField` com dois relógios (ValidFrom/To, RecordedAt).

6.2. Mudança de valor emite `instrument.updated` (com `changes[]`) pelo outbox transacional; mesma transação do dado.

6.3. Instrumento novo com conflito crítico fica Pending e não é publicado (`instrument.created` não emitido para publicação; status visível como Pending).

6.4. Campos ImmutableAfterIssue (termos do CDB) mudados após emissão vão para Held.

6.5. **Critérios de aceite:**
- CDB com fonte única válida: publicado com todos os campos consolidados.
- Segunda fonte trazendo 112% com 110% vigente: Held, valor mantido, conflito aberto.
- Reprocessar os mesmos claims: nenhum novo ResolvedField, nenhum evento.

### 7. Query API

7.1. Consulta por `instrument_id` e por alias (id_type + id_value), com asOf opcional.

7.2. Devolve campos consolidados, version e pending/hold markers.

7.3. **Critérios de aceite:**
- GET por alias CETIP CDBR260086U devolve o CDB consolidado.
- GET por ISIN BRENBRACNOR2 devolve as duas linhas (ENBR3, ENBR3F) ou explicita a ambiguidade.
- asOf no passado devolve a visão histórica (ValidFrom/To).

### 8. Critérios de saída gerais (da AGENTS.md)

- Cadastro consultável por identificador.
- Histórico bitemporal consultável.
- Reprocessamento a partir do Landing.
- Testes das regras de decisão (survivorship, identidade, mapeador) verdes.

4.8. **Guarda de escopo da fase.** Payload cujo Kind resolvido esteja fora do escopo (ações, units, BDRs, FIIs, ETFs, CDB) é ignorado com motivo registrado (ex.: fundo de balcão em `funds.json`), sem criar instrumento e sem virar quarentena. Fundos fora de bolsa, derivativos e qualquer payload de preço não entram no pipeline da fase.
