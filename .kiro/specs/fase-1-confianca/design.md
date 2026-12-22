# Design — Fase 1

Fonte de verdade: `docs/spec/01-servicos.md` (Quality, Registry), `04-survivorship.md` (Manual, recálculo, SLA), `08-preco-e-fontes.md` (escopo e ajuste por fonte), `09-eventos.md`, `10-infra-e-configuracao.md` e `11-solucao-e-acesso.md`. Este documento só decide o que a Fase 1 concreta. O ponto de partida é o código da Fase 0 em `main`.

## Estrutura da solução (Fase 1)

```
src/
  InstrumentManager.Contracts      # + schemas Avro (Schemas/*.avsc), serialização Avro, novos eventos admin
  InstrumentManager.Domain         # + perfil de fonte, decisão de escopo, comparação Shadow (puro)
  InstrumentManager.Sources        # mapper do Inoa sem guarda de escopo fixa; NelogicaMapper (cadastro)
  InstrumentManager.Messaging      # novo: produtor e consumidor Kafka, registry de schemas, DLQ
  InstrumentManager.Registry.Client# novo: carga da configuração ativa, cache, padrão seguro, reload por evento
  InstrumentManager.Telemetry      # novo: OpenTelemetry dos hosts e spans das etapas do lote (decisão 23)
  InstrumentManager.Landing        # + flag de mudança cadastral, retenção
  InstrumentManager.Normalizer     # + aplica perfil (Off/Shadow), candidate por Kafka, aplica decisão de identidade
  InstrumentManager.Master         # + Kafka real, instrument.state, Shadow, recálculo por política, dq.resolved
  InstrumentManager.Query.Api      # + autenticação e audiência
  InstrumentManager.Quality        # novo: worker + API de curadoria
  InstrumentManager.Admin.Api      # novo: Registry
  InstrumentManager.Admin.Web      # novo: React + TypeScript (Vite)
tests/
  InstrumentManager.Domain.Tests, Sources.Tests, Contracts.Tests, Integration.Tests
  InstrumentManager.Admin.Web      # testes do front ficam no próprio projeto (Vitest)
```

`Messaging` e `Registry.Client` são bibliotecas para não repetir infraestrutura em cada host. Os hosts continuam finos.

## Fluxo

```
Inbox por fonte (data/inbox/inoa, data/inbox/nelogica) → Landing (raw_batches + flag cadastral) → Normalizer
  → perfil da fonte (Registry): Off descarta | Shadow marca | Active segue
  → instrument.candidate: Kafka im.instrument.candidate.v1 (ou candidate_inbox)
  → Master: claims (Active e Shadow), survivorship só com Active,
            comparação Shadow → shadow_divergence + dq.shadow-divergence-detected
            ResolvedField + read model + outbox na mesma transação
  → outbox → Kafka: im.instrument.events.v1, im.instrument.state.v1 (compactado), im.dq.v1
  → Quality: issue a partir de dq.conflict-detected → SLA → decisão → dq.resolved
             relatório Shadow a partir de dq.shadow-divergence-detected (sem issue)
             notificações no Admin; métricas → Prometheus → Grafana (painéis e alertas)
  → Master (campo) / Normalizer (identidade) aplicam a decisão
  → consumidores leem events e state no Kafka (o Data Lake fica para a Fase 4)

Admin.Api (Registry) → policy.changed / source.registered em im.admin.v1
  → hosts recarregam; Master recalcula sobre os claims quando a política de survivorship muda
```

## Decisões

1. **Kafka na Fase 1, `raw.*` fora.** Outbox, candidate, `dq.*` e `admin` vão para o Kafka. `raw.received` e `raw.stored` continuam nas tabelas do PostgreSQL da Fase 0, porque o Connectors.Host não entra nesta fase e a cadeia Landing → Normalizer já funciona e é idempotente. Trocar depois é só adaptador, como no ADR da candidate inbox.
2. **Candidate com dois transportes.** `Normalizer:CandidateTransport` aceita `Inbox` ou `Kafka`; o Master lê da fonte configurada em `Master:CandidateTransport` (mesmos valores). Pelo Kafka, o Master registra na `candidate_inbox` o `EventId` aplicado, que é a deduplicação e herda a retenção da inbox. O compose usa Kafka. O `event_id` determinístico da Fase 0 continua sendo a chave de idempotência nos dois.
3. **Avro com JSON nos valores.** Os records de `Contracts` continuam a fonte do contrato em C#. Os `.avsc` ficam em `Contracts/Schemas/<evento>/v<n>.avsc`, versionados no repositório. `JsonElement` vira `string` com o JSON do valor; o serializador converte. Campo novo entra opcional com default (`union` com `null`).
4. **Compatibilidade em teste, não só no registry.** Um teste lê todas as versões de cada schema e valida a resolução Avro (writer antigo, reader novo). O registry também valida no registro, mas o teste pega a quebra antes do deploy.
5. **Confluent Schema Registry.** Serialização Avro com `Confluent.SchemaRegistry.Serdes.Avro` e o formato no fio do Confluent (byte mágico + id do schema). No compose, a imagem do Confluent Schema Registry; na AWS, o mesmo registry junto do MSK. Estratégia de nome do subject: `TopicNameStrategy` (`<tópico>-value`), com compatibilidade `BACKWARD` configurada por subject. Cada `.avsc` é o record do evento (campos do envelope mais `data`); um tópico com vários eventos (`events`, `dq`) registra a união dos records, e evento novo entra no fim da união, o que é compatível para trás. O produtor registra o schema do tópico no primeiro uso e escreve com esse id (`UseSchemaId`). A fronteira para os testes é o `ISchemaRegistryClient` do próprio Confluent; os testes de integração sobem o Schema Registry em contêiner.
6. **Tópicos e configuração.** Criados por um job de init no compose e por IaC na AWS:

   | Tópico | Chave | Política |
   | --- | --- | --- |
   | `im.instrument.candidate.v1` | identificador preferencial | retenção 7 dias |
   | `im.instrument.events.v1` | InstrumentId | retenção 14 dias |
   | `im.instrument.state.v1` | InstrumentId | compactado |
   | `im.dq.v1` | InstrumentId | retenção 30 dias |
   | `im.admin.v1` | SourceId ou caminho | compactado por chave de configuração |
   | `im.ingest.v1` | SourceId:BatchId | retenção 14 dias (decisão 26) |
   | `<tópico>.dlq` | a original | retenção 30 dias |

7. **DLQ e retentativa.** Consumidor tenta N vezes com backoff (`Microsoft.Extensions.Resilience`), depois publica na `.dlq` com cabeçalhos de motivo, tópico, partição e offset, e confirma o offset. Comando `dlq replay <tópico>` republica no tópico original. Idempotência por `EventId`, como na Fase 0.
8. **`instrument.state` sai da outbox.** Na mesma transação que grava a versão, o Master grava na outbox o `instrument.state` com o registro completo (mesma forma do read model: `fields` por caminho, aliases, `version`, `isPending`, `heldFields`). Instrumento Pending não emite state. O comando `publish-state` lê o read model e grava na outbox um state por instrumento, com `EventId` derivado de `InstrumentId` + `version` para não duplicar no tópico.
9. **Registry no PostgreSQL do Admin.Api.** Tabelas `registry_item` (tipo, chave), `registry_version` (conteúdo JSON, status, autor, aprovador, motivo, `effective_from`) e `registry_audit`. Status: `Draft → PendingApproval → Approved → Active → Superseded`, ou `Rejected`. A ativação acontece na aprovação ou no `effective_from`, por um job. Quatro olhos: aprovador diferente do autor, verificado na API e por constraint.
10. **Tipos de configuração:** `SourceProfile` (fonte, `CanCreateInstruments`, alvos com classes, prefixos de caminho e modo, SLA de frescor), `FieldPolicySet` (o formato atual do `field-policy.v1.json`), `CurationSla` (criticidade × classe → prazos e destinatários de aviso, responsável e alerta), `RetentionPolicy` (por fonte: dias para lote com e sem mudança cadastral; dias da `candidate_inbox` e da `outbox`).
11. **Cliente do Registry.** `Registry.Client` carrega a versão ativa por HTTP no início, guarda a última em disco local do host e recarrega ao consumir `policy.changed` ou `source.registered`. Ordem de fallback: Registry → última carregada → padrão do código. Os padrões do código reproduzem a Fase 0 (perfil do Inoa com as seis classes em Active, a semente de política, inbox de 7 dias).
12. **Escopo no Normalizer, decisão pura no Domain.** `ScopeDecider.Decide(profile, kind, path)` devolve Active, Shadow ou Off. O `InoaMapper` deixa de ignorar por classe (`InScope` sai); continua ignorando o que não sabe mapear (derivativos), com motivo "sem mapeamento". O candidate carrega o modo em cada claim (campo novo opcional `Mode`, padrão Active). Off sai antes do candidate.
13. **Shadow no Master.** Claims Shadow são gravados no `claim` com `mode = 'Shadow'`. A survivorship do registro usa só Active. Para cada caminho com claim Shadow, o Master roda o engine uma segunda vez incluindo os Shadow e, se o vencedor ou o outcome mudarem, grava em `shadow_divergence` (instrumento, caminho, valor Active, valor que venceria, fonte, quando) e emite `dq.shadow-divergence-detected` no `im.dq.v1`. Nada disso vai ao read model nem aos eventos do instrumento. Caminho que a fonte Shadow não traz não é divergência: entra na métrica de cobertura da fonte. Ao passar o alvo para Active, os claims Shadow gravados **não** são promovidos: concorrem os que chegarem a partir da ativação, ou o histórico via `reproject --source`.
14. **Recálculo por política.** Ao receber `policy.changed` de `FieldPolicySet`, o Master recalcula os instrumentos das classes e caminhos afetados a partir dos claims gravados (não do Landing), em lotes, com a mesma transação por instrumento da Fase 0. Só campo com resultado diferente gera `ResolvedField` novo e evento. Mudança de alvo (Off → Active) não recalcula sozinha: exige `reproject --source <id>` a partir do Landing, porque os claims nunca foram gravados.
15. **Quality é dono da issue, não da detecção.** O conflito de campo continua detectado no Master (é a survivorship que sabe) e sai como `dq.conflict-detected`. O Quality consome e cria a issue. A quarentena de identidade do Normalizer passa a emitir `dq.conflict-detected` com categoria `Identity`. O catálogo do `09-eventos.md` muda: produtor de `dq.conflict-detected` passa a ser Master e Normalizer; o Quality produz `dq.resolved`. A quarentena grava o evento na `normalizer_outbox` (não na `outbox` do Master): os hosts compartilham o banco, e a migração do Master cria `outbox` sem `IF NOT EXISTS`, no mesmo padrão da `admin_outbox`. O Normalizer publica no `im.dq.v1`; sem Kafka, o dreno vai para o log.
16. **Contratos `dq.*` ganham campos opcionais.** `DqConflictDetected`: `Category` (`Field`, `Identity`, `SourceFreshness`; padrão `Field`), `Criticality`, `InstrumentKind`. `DqResolved`: `Category`, `IssueId`, `Value` (JSON informado pelo curador quando não escolhe um claim), `ValidTo` (validade do override), `TargetInstrumentId` (decisão de identidade). `WinningClaimId` fica vazio quando o curador informa valor. Todos opcionais, compatíveis para trás. Evento novo `dq.shadow-divergence-detected` (`InstrumentId`, `Path`, `SourceId`, valor Active, valor Shadow, outcome que resultaria), no `im.dq.v1`, consumido pelo Quality para o relatório Shadow.
17. **Decisão aplicada como claim da curadoria.** O Master grava um claim com `SourceId = KnownSources.Curatorship`, o valor escolhido e a validade, e roda a survivorship do campo (o engine já dá precedência ao Manual). Expirada a validade, o claim deixa de valer e o campo volta ao cálculo normal no próximo processamento ou no job de expiração.
18. **SLA e escalonamento no Quality.** Um job periódico compara a idade de cada issue aberta com o `CurationSla` e registra a etapa atingida (aviso, responsável, alerta), chamando `INotifier`. A implementação grava uma notificação no Quality (tabela `notification`, com destinatário por papel ou usuário, lida ou não), exposta pela API e mostrada na Admin.Web. Não há chat nem e-mail nesta fase. As mesmas situações viram métricas (issues por etapa de SLA, fontes atrasadas), e os alertas de operação ficam no Grafana (decisão 23). Frescor por fonte: o mesmo job compara o último `raw_batches.recorded_at` de cada fonte com o SLA de frescor do perfil e abre issue `SourceFreshness` (uma aberta por fonte por vez).
19. **Retenção.** O Landing calcula o hash cadastral pelo mapper da fonte (`InoaNormalizer.CadastralHash` para o Inoa) e grava `cadastral_hash` e `cadastral_change` em `raw_batches`. Um job de retenção por fonte apaga objeto e linha dos lotes vencidos, exceto o último de cada chave (arquivo) e os referenciados por claim de `ResolvedField` vigente (`claim.batch_id`). Na AWS, a limpeza do objeto vira tag de lifecycle no S3.
20. **Data Lake fora da Fase 1.** O ADR "Data Lake por tópico e por snapshot" continua valendo, mas a integração (snapshot em S3 pelo Distribution e o contrato com o time do Lake) vai para a Fase 4, depois das fases 2 e 3. A Fase 1 entrega o que já serve a qualquer consumidor: `events` e `state` no Kafka com schema registrado e o `publish-state` para bootstrap.
21. **Autenticação.** JWT Bearer nas três APIs, com a claim de audiência (`internal` ou `partner:<id>`) e papéis. Amazon Cognito é o provedor nos ambientes dev, stag e prod: um user pool para pessoas (Admin.Web, com os papéis como grupos do Cognito) e app clients com client credentials para chamadas entre serviços e, no futuro, parceiros. Para testes locais e no compose, um emissor local de tokens (usuários `curator`, `approver`, `admin`, `reader`), habilitado só no ambiente `Local`. A validação do token é a mesma nos dois casos; só muda o emissor configurado.
22. **Admin.Web mínima.** Vite + React + TypeScript, chamando Admin.Api e a API de curadoria. Quatro telas: fila de curadoria (filtros por categoria, criticidade e SLA), detalhe da issue (claims em disputa, escolher claim ou informar valor, validade, descartar), perfil da fonte (alvos e modo, propor mudança, e o relatório Shadow da fonte: divergências por caminho e cobertura) e aprovações pendentes (aprovar ou rejeitar com motivo). No cabeçalho, uma central de notificações (contador de não lidas e lista). Sem edição de política de campo na UI nesta fase (vai por API).
23. **Observabilidade e alertas.** OpenTelemetry (traces e métricas) em todos os hosts, propagando o contexto pelos cabeçalhos do Kafka e o `CorrelationId` (BatchId) como atributo. O coletor OTLP exporta métricas para o Prometheus, e o Grafana lê dele. No repositório, em `ops/grafana/`, ficam os painéis (fontes, curadoria, Shadow, Kafka e DLQ) e as regras de alerta (issue que passou da etapa de alerta, fonte atrasada, DLQ crescendo, divergência Shadow acima de um limiar, Registry fora do ar com padrão do código em uso), provisionados por arquivo. No compose, Prometheus e Grafana locais com esse provisionamento. Na AWS, o mesmo provisionamento na instância de Grafana e Prometheus da empresa.
    - *Contexto fora do Kafka (T-30).* Onde a passagem entre etapas é uma tabela (`raw_batches` do Landing para o Normalizer, `normalizer_outbox` e `outbox` do Master para o dispatcher), a linha guarda o `traceparent` W3C de quem a gravou (coluna `trace_parent`, nula sem tracing) e a etapa seguinte abre o span como filho dele. Assim o lote forma um único trace com raiz no Landing, sem trace id sintético. As outboxes do Quality e do Admin.Api não guardam contexto: o que publicam nasce de decisão na API ou de mudança no Registry, não do lote.
    - *Traces no compose.* O coletor envia os traces a um Jaeger local, que o Grafana lê como fonte de dados. Na AWS, o backend de traces da empresa.
    - *Métricas por nome no Prometheus* (o exportador do coletor troca ponto por sublinhado, acrescenta `_total` aos contadores e `_seconds` ou `_ratio` pela unidade): `quality_sources_lag_seconds` e `quality_sources_delayed` (atraso por fonte), `normalizer_scope_claims_discarded_total` (descartes por escopo), `master_shadow_divergences_total` e `master_shadow_coverage_total` (Shadow), `quality_conflicts_open` (conflitos abertos por criticidade), `quality_issues_sla` (issues por etapa), `im_dlq_pending` e `im_dlq_oldest_age_seconds` (DLQ), `master_fields_coverage_ratio` (cobertura de campos por classe, renovada a cada 5 min a partir do valor vigente), `im_registry_config_origin` (origem da configuração) e `im_messaging_*_total` (vazão por tópico).
24. **Nelogica como fonte Shadow de cadastro em desenvolvimento.** Exercita o Shadow com uma fonte real de formato, mas pobre em campos. `NelogicaMapper` (função pura, mapa do `06-fonte-nelogica.md`) gera claims de `name`, `currency`, `status`, `identifiers.ISIN`, `identifiers.TICKER`, `equity.lotSize`, `equity.tickSize` e o CNPJ (emissor ou fundo, conforme o `instrumentType`); derivativos e `lastPrice` ficam de fora. O Landing ganha um diretório de entrada por fonte. O perfil da Nelogica é `CanCreateInstruments = false` (instrumento sem match vira referência pendente, como manda o `AGENTS.md`), Shadow nas classes da fase no ambiente `Local` e em dev, e Off em stag e prod, como diz o `06-fonte-nelogica.md`. Os fixtures são sintéticos, montados a partir de `samples/nelogica/instrument.schema-example.json` para instrumentos dos samples do Inoa (ENBR3F), com divergências e campos ausentes de propósito. A classe da ação (ON, PN) não vem da Nelogica e não é derivada do ticker.
25. **Diário de eventos na Admin.Api.** A Admin.Api consome `im.admin.v1`, `im.dq.v1`, `im.instrument.events.v1` e `im.ingest.v1` com grupo próprio (`admin.event-log`) e grava cada envelope em `admin_event_log` (`event_id` único, tipo, tópico, subject, `occurred_at`, correlation, causation e o payload em JSON). A tela Eventos da Admin.Web (papel `admin`) lê `GET /events`, que junta esse diário com a trilha do próprio Registry (`registry_audit`: proposta, envio, aprovação, rejeição, ativação e cancelamento), da mais recente para a mais antiga, com filtros por origem, tipo e texto (subject ou correlation) e paginação por cursor. A retenção é `Admin:EventLog:RetentionDays` (30 dias por padrão). A Admin.Api não lê tabela de outro host. `instrument.state` e `instrument.candidate` ficam fora do diário: repetem o que já está nos eventos de mudança e têm volume alto.
26. **Resumo do lote normalizado.** O Normalizer publica `ingest.batch-normalized` em `im.ingest.v1` (chave `SourceId:BatchId`), um por lote processado, gravado na `normalizer_outbox` na mesma transação que marca o lote como processado. O resumo traz quantos candidates saíram e os itens que não viraram candidate, agrupados por motivo (`ScopeOff`: perfil da fonte em Off; `MapperOutOfScope`: classe que o mapeador não cobre; `Unmapped`: falha de mapeamento; `Quarantined`: identidade em quarentena), com classe, quantidade, até cinco exemplos e a versão do perfil em uso. É um evento por lote, não por item, para que um arquivo com milhares de fundos fora do escopo não inunde o tópico.
27. **Ajustes da Admin.Web depois do primeiro roteiro.** A proposta de perfil ganha vigência opcional (agendar pela tela). Um seletor de tema (claro, escuro ou do sistema) fica no cabeçalho e é guardado no navegador. A fila e o detalhe da issue mostram o nome do instrumento: o `dq.conflict-detected` v3 ganha o campo opcional `InstrumentName`, e a Quality o grava na issue. As notificações passam a ter texto em português. Ao informar valor, a tela pede confirmação quando o número fica abaixo da metade do menor ou acima do dobro do maior claim numérico em disputa. É só um aviso de digitação, não uma regra de domínio.

## Componentes principais

### Domain (puro)

- `SourceProfile`, `SourceTarget`, `SourceMode` e `ScopeDecider`.
- `ShadowComparer`: recebe o resultado Active e o resultado com Shadow, devolve a divergência ou nada.

### Sources

- `NelogicaMapper` (cadastro, puro) e o adaptador de arquivo da Nelogica.
- `SlaEvaluator`: idade da issue + SLA → etapa.
- `RetentionDecider`: lote + política + referências → manter ou apagar.

### Messaging

- `KafkaProducer` e `KafkaConsumerHost<T>` sobre `Confluent.Kafka`, com serialização Avro, cabeçalhos de trace, retentativa e DLQ.
- Confluent Schema Registry (`Confluent.SchemaRegistry`), atrás de `ISchemaRegistry` para os testes.

### Registry.Client

- `IRegistryConfig<T>` com `Current`, fallback em cascata e reload por evento.

### Hosts novos

- **Admin.Api:** Minimal API do Registry, persistência, quatro olhos, job de ativação por vigência, emissão de `policy.changed` e `source.registered` pela própria outbox.
- **Quality:** consumidor de `im.dq.v1`, tabelas `issue`, `issue_event`, `notification` e `shadow_report`, job de SLA e frescor, API de curadoria, de notificações e do relatório Shadow, emissão de `dq.resolved` pela própria outbox.

## Testes

- **Unit (Domain):** `ScopeDecider` (alvos por classe e prefixo, precedência), `ShadowComparer`, `SlaEvaluator`, `RetentionDecider`, casos 10 e 13 do `04-survivorship.md` revisitados com política vinda do Registry.
- **Contracts:** round-trip Avro de todos os eventos e compatibilidade entre versões dos `.avsc`.
- **Integration:** Testcontainers com PostgreSQL e Kafka (e o registry de schemas). Pipeline do CDB por Kafka até o `state`; DLQ; recálculo por política; Shadow com a Nelogica; curadoria ponta a ponta (Pending → issue → decisão → publicado); retenção com `TimeProvider` fixo.
- **Admin.Web:** Vitest nos componentes das quatro telas; o fluxo completo é verificado no compose (roteiro do README).
- **Fixtures:** os samples de `samples/inoa/` e os fixtures sintéticos da Nelogica (decisão 24).

## Riscos e aberturas

Todas as aberturas foram decididas ao revisar a spec:

- **Registry de schemas:** Confluent (decisão 5).
- **Identidade:** Cognito em dev, stag e prod, com emissor local para testes locais (decisão 21).
- **Retenção:** padrões propostos aceitos e parametrizáveis (decisão 19 e abaixo).
- **Data Lake:** movido para a Fase 4 (decisão 20).
- **Segunda fonte para o Shadow:** Nelogica em Shadow no ambiente local e em dev, com fixtures sintéticos até haver payload real e respostas às perguntas do `06-fonte-nelogica.md` (decisão 24).
- **Alertas:** notificações na Admin.Web e alertas no Grafana, sem chat (decisões 18 e 23), com os padrões de SLA abaixo, todos configuráveis.
- **Grafana e Prometheus na AWS:** a instância da empresa. O provisionamento de `ops/grafana/` é aplicado nela; no compose, instâncias locais com os mesmos arquivos (decisão 23).

**SLA de curadoria (padrão do código).** Fica na `CurationSla` do Registry, por criticidade e classe; mudar os prazos, as etapas ou os destinatários é uma nova versão aprovada, sem deploy:

| Criticidade | Aviso | Responsável | Alerta |
| --- | --- | --- | --- |
| Critical, e instrumento Pending (não publicado) | 2 h | 4 h | 1 dia útil |
| Normal | 1 dia útil | 2 dias úteis | 3 dias úteis |
| Low | 3 dias úteis | 5 dias úteis | 10 dias úteis |

Destinatários padrão: o aviso para quem está atribuído (ou o papel `curator` sem atribuição); responsável e alerta também para `approver`. A etapa de alerta e a fonte atrasada disparam regra no Grafana; o limiar das regras fica nos arquivos de `ops/grafana/`.

**Frescor por fonte (padrão do código).** Fica no `SourceProfile` do Registry. Inoa: issue `SourceFreshness` se nenhum lote chegar em 26 h num dia útil (supõe carga diária). Nelogica em Shadow: sem SLA de frescor nesta fase.

**Retenção (padrão do código).** Fica na `RetentionPolicy` do Registry, por fonte: 24 meses para lote com mudança cadastral e 30 dias para os demais; `candidate_inbox` 7 dias; `outbox` publicada pelo prazo da política.

**Riscos:**

- Recalcular política sobre muitos instrumentos pode demorar; o recálculo roda em lotes e é retomável pelo último instrumento processado.
- Com dois transportes de candidate, os testes de integração cobrem os dois até a inbox ser aposentada (fora desta fase).
- A Nelogica em Shadow com poucos campos gera muitas ausências; por isso ausência não é divergência e não abre issue. O relatório mostra divergência e cobertura separadas.
- Fixture sintético da Nelogica prova o mecanismo, não a qualidade real da fonte; a comparação real fica para quando o payload chegar.
