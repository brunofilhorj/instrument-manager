# Design — Fase 0

Fonte de verdade: `docs/spec/02-modelo.md`, `03-identidade.md`, `04-survivorship.md`, `07-fonte-inoa.md`, `09-eventos.md`. Este documento só decide o que a Fase 0 concreta.

## Estrutura da solução (Fase 0)

```
src/
  InstrumentManager.Contracts      # eventos, DTOs, envelopes
  InstrumentManager.Domain         # modelo canônico, survivorship, identidade (sem I/O)
  InstrumentManager.Sources        # IInstrumentSource, IInstrumentMapper, adaptador Inoa
  InstrumentManager.Landing        # host: armazenamento imutável + raw.stored
  InstrumentManager.Normalizer     # host: Identity Resolution + mapeador + candidate
  InstrumentManager.Master         # host: claims, survivorship, outbox
  InstrumentManager.Query.Api      # host: modelo de leitura
tests/
  InstrumentManager.Domain.Tests
  InstrumentManager.Sources.Tests
  InstrumentManager.Integration.Tests
```

Em `.NET 10`, nullable habilitado, xUnit. Mapeadores e engine são assemblies de funções puras; hosts ficam finos.

## Fluxo

```
Arquivo/Kafka (Inoa payload)
  → Connectors.Host: raw.received (BatchId, hash)
  → Landing: grava objeto imutável (S3 ou disco local em dev), emite raw.stored (URI, hash)
  → Normalizer: IInstrumentSource(Inoa) → IInstrumentMapper(InoaPayload)
      → claims + identificadores normalizados
      → Identity Resolution (cascata, aliases, criação UUID v7)
      → instrument.candidate (claims, matchScore, InstrumentId ou pendência)
  → Master: persiste claims, roda ISurvivorshipEngine por campo,
      grava ResolvedField + outbox (instrument.created/updated/status-changed,
      dq.conflict-detected)
  → Kafka (im.instrument.events.v1 / im.instrument.state.v1)
  → Query.Api: modelo de leitura próprio (projeção dos eventos ou leitura direta)
```

Em dev, Kafka é opcional: o Query pode ler a projeção direto do PostgreSQL (tabela de leitura atualizada na mesma transação do outbox). O contrato de eventos permanece idêntico.

Sem Kafka, o `instrument.candidate` vai do Normalizer ao Master pela tabela `candidate_inbox` do PostgreSQL, com o mesmo envelope do tópico (ADR "Candidate por inbox no PostgreSQL na Fase 0"). Assim os hosts rodam em processos separados.

## Decisões

1. **Transporte de entrada.** `IInstrumentSource` com dois adaptadores: `FileSource` (diretório com payloads, Fase 0 obrigatório) e `KafkaSource` (esqueleto compilável, sem consumo real). O mapeador é único por formato (JSON do Inoa), independente do transporte.
2. **Landing em dev.** Storage abstraído (`IRawStorage`: `S3RawStorage`, `LocalDiskRawStorage`). Payload imutável, nomeado por hash; metadados (formato, fonte, BatchId) numa tabela `Raw_Batches`.
3. **Identity Resolution mora no Normalizer** (conforme spec 03), dono de `Instrument_Aliases`. Cache Redis fica como interface (`IAliasCache` com implementação `InMemory` na Fase 0 e stub Redis).
4. **Criação de instrumento.** Só fontes de cadastro (Inoa, `CanCreateInstruments=true`) criam. Upsert no índice único serializa a criação; em caso de corrida, refaz a resolução.
5. **Persistência.** PostgreSQL com tabelas: `Instrument`, `Security`, `Instrument_Aliases` (índices únicos parciais conforme spec 03), `Claim`, `ResolvedField`, `Outbox`, `Quarantine`, `Pending_References`. Migrações versionadas.
6. **Outbox transacional.** Evento e dado na mesma transação; worker publica no Kafka (opcional em dev). Idempotência do consumidor por EventId.
7. **Query.** Tabela de leitura `Instrument_Read` (projeção dos ResolvedField + aliases), endpoint `GET /instruments/{id}` e `GET /instruments/by-alias?idType=...&idValue=...&asOf=...`. Sem joins com o modelo de escrita.
8. **Kind por regra, não por categoria da fonte.** `KindResolver` combina cfiCode, consolidatedAssetCode e instrumentCategory (spec 07, achado 6). Discordância abre conflito de qualidade. Fica em `Domain`, função pura com tabela de regras.
9. **Frescor e clocks.** `AsOf` do survivorship é o `RecordedAt` do batch. Todos os hosts usam `TimeProvider` injetável para testes.
10. **Priors de política.** Na Fase 0 a política vem de um arquivo de configuração versionado em `Contracts` (semente do Registry), carregado por `ISurvivorshipPolicy`. Mudança de política na mão não dispara recálculo automático (fica fora do escopo), mas o recálculo batch a partir do Landing é executável por linha de comando.

## Componentes principais

### Domain (puro)

- `SurvivorshipEngine` — algoritmo dos 8 passos do spec 04, outcomes completos, grupos de campos.
- `KindResolver` — regras por cfiCode/consolidatedAssetCode/instrumentCategory.
- `AliasCascadeResolver` — ordem de cascata por classe; entrada: identificadores normalizados; saída: match, conflito ou nenhum.
- Records do modelo: `Instrument`, `Security`, `ClaimRecord`, `ResolvedField`, `FieldPolicy`, `NormalizedIdentifier`.

### Sources

- `IInstrumentSource` (transporte) e `IInstrumentMapper` (formato).
- `InoaFileSource`, `InoaKafkaSource` (esqueleto), `InoaMapper`.
- `InoaNormalizer` (funções puras): datas (`DateOnly` sem fuso, sentinelas), CNPJ (14 dígitos, valida DV), texto, país, exclusão de campos diários e dados pessoais.

### Normalizer host

- Consome `raw.stored`, baixa o payload, roda mapper + identidade, publica `instrument.candidate`.
- Escreve em `Instrument_Aliases` e `Instrument`/`Security` (criação).

### Master host

- Consome `instrument.candidate`, persiste claims, resolve campo a campo, persiste/fecha ResolvedField, outbox, quarentena/Pending.

### Query host

- ASP.NET Core minimal API, leitura do `Instrument_Read`, marcadores de Pending/Held, asOf.

## Testes

- **Unit (Domain):** 13 casos do spec 04 (parametrizados), KindResolver, AliasCascade (incluindo ENBR3/ENBR3F), InoaMapper por fixture.
- **Integration:** Testcontainers PostgreSQL; pipeline inteiro por arquivo: ingerir `equities.json` + `cdb-cdbr260086u.json` + `debts-etf-idkaetf11.json` (e `funds.json` como caso fora de escopo, ignorado com motivo), consultar por alias, verificar histórico e outbox; reprocessamento idempotente.
- **Fixtures:** arquivos de `samples/inoa/` copiados como fixtures de teste (não duplicados).

## Riscos e aberturas

- Significado de `isConfirmed`, `isPublishable` e `adminApprovalStatus` segue aberto (spec 07); mapeamos como estão e não bloqueamos publicação exceto quando `isConfirmed=false` for confirmado como registro não confirmado.
- Payloads reais de units, BDR e FII ainda não existem em samples; o mapper cobre a estrutura de equities e esses testes ficam marcados como pendentes de fixture. `funds.json` é um fundo de balcão genérico (sem ticker), fora do escopo da Fase 0; o pipeline o ignora com motivo registrado, e a resolução por CVM_CNPJ_SUBCLASS só entra quando fundos entrarem em escopo.

## Fixtures pendentes (samples a acrescentar)

A execução das tasks não depende deles; os testes correspondentes entram quando o sample chegar. Cada arquivo do Inoa é um registro.

| Sample a obter | Para quê | Tarefa impactada |
| --- | --- | --- |
| ENBR3 (lote padrão) | Par do teste de identidade ENBR3/ENBR3F, mesmo ISIN, securityIDs diferentes | T-13, T-35 |
| Unit (ticker 11) | Classe renda variável (shareClass UNIT) | T-17, T-36 |
| BDR (ex.: AAPB34) | Classe BDR, shareClass BDR | T-17, T-36 |
| FII (ex.: HGLG11) | Fundo negociado em bolsa com CNPJ válido, taxas e cotização D+n | T-17, T-36 |
| Segundo CDB (pré-fixado ou CDI + spread) | As três formas da taxa estruturada (indexer + indexPercent + fixedRate) | T-17, T-37 |
| Debênture e Tesouro | Fora da Fase 0; cupom, amortização e convenções (spec 07, para confirmar) | pós-fase 0 |
- `interestRate` unidade a confirmar; na Fase 0 gravamos `indexPercent` como `decimal` 103,5 sem interpretar.
