# Tasks — Fase 1 (confiança e distribuição)

Ordem sequencial. Cada tarefa termina com build + testes verdes. Um commit pequeno por task, só quando o usuário pedir.

**Como executar:** `./scripts/task.sh fase-1-confianca T-NN` — extrai só o bloco. Não abra este arquivo inteiro.

| Grupo | Foco | Tasks |
|------|------|-------|
| 1 | Kafka e contratos Avro | T-01 → T-07 |
| 2 | Estado e bootstrap | T-08 → T-09 |
| 3 | Registry | T-10 → T-15 |
| 4 | Escopo por fonte e Shadow | T-16 → T-19 |
| 5 | Qualidade e curadoria | T-20 → T-24 |
| 6 | Retenção | T-25 → T-26 |
| 7 | Segurança e audiência | T-27 |
| 8 | Admin.Web | T-28 → T-29b |
| 9 | Observabilidade | T-30 |
| 10 | Fechamento | T-31 → T-32 |

---

## Grupo 1 — Kafka e contratos Avro

- [x] T-01 — Kafka, Schema Registry e coletor OTLP no compose

**Objetivo:** Infra local da Fase 1 de pé, sem mudar os hosts.

**Entradas:** `design.md` (decisão 6, Estrutura), `docker-compose.yml` atual, `docs/spec/10-infra-e-configuracao.md`

**Passos:**
1. Acrescentar ao compose: Kafka em modo KRaft (um broker), Confluent Schema Registry e coletor OpenTelemetry com exportação para console.
2. Serviço de init que cria os tópicos da decisão 6 com retenção e compactação.
3. Portas só na interface local, como o PostgreSQL. Segredos no `.env`, nunca no compose.
4. Atualizar o README da solução com as portas novas.

**Saída:** `docker compose up` sobe a Fase 0 como antes, mais Kafka com os tópicos, o Schema Registry e o coletor.

---

- [x] T-02 — Projeto Messaging: produtor, consumidor e DLQ

**Objetivo:** Infra Kafka reutilizável pelos hosts.

**Entradas:** `design.md` (decisões 6 e 7, Messaging), `docs/spec/09-eventos.md` (convenções)

**Passos:**
1. Criar `InstrumentManager.Messaging` com `Confluent.Kafka`: produtor com chave e cabeçalhos (`EventId`, `Type`, `SchemaVersion`, `CorrelationId`, contexto de trace) e `KafkaConsumerHost<T>` como `BackgroundService`.
2. Serializador plugável (`IEventSerializer`). Nesta task, JSON do envelope; o Avro entra na T-03.
3. Retentativa com backoff (`Microsoft.Extensions.Resilience`) e, esgotada, publicação na `<tópico>.dlq` com cabeçalhos de motivo, tópico, partição e offset; confirma o offset.
4. Commit do offset só depois do processamento (ao menos uma vez).
5. Testes com Testcontainers Kafka: entrega, reentrega após falha transitória e desvio para a DLQ.

**Saída:** Biblioteca testada, ainda sem uso pelos hosts.

---

- [x] T-03 — Schemas Avro e Confluent Schema Registry

**Objetivo:** Contratos públicos em Avro, registrados.

**Entradas:** `requirements.md` §1, `design.md` (decisões 3 e 5), `src/InstrumentManager.Contracts`

**Passos:**
1. `.avsc` em `Contracts/Schemas/<evento>/v1.avsc` para os eventos do requisito 1.2. `JsonElement` vira `string` com o JSON do valor.
2. Serializador Avro (`IEventSerializer`) que converte record ↔ Avro, incluindo os valores JSON.
3. Serialização com `Confluent.SchemaRegistry.Serdes.Avro` (formato no fio do Confluent), subject `<tópico>-value` com compatibilidade `BACKWARD`; registro do schema no primeiro uso; `ISchemaRegistry` só para isolar os testes.
4. Testes de round-trip Avro de todos os eventos com dados dos samples.

**Saída:** Todo evento público serializa e desserializa em Avro com schema registrado no registry local.

---

- [x] T-04 — Teste de compatibilidade backward dos schemas

**Objetivo:** Quebra de contrato falha antes do deploy.

**Entradas:** T-03, `design.md` (decisão 4), `docs/spec/09-eventos.md` (versionamento)

**Passos:**
1. Teste que, para cada evento, lê todas as versões `v<n>.avsc` e valida a resolução Avro com writer antigo e reader novo.
2. Teste negativo com um schema de exemplo que acrescenta campo obrigatório sem default.
3. Documentar no README de Contracts a regra: campo novo é opcional com default; quebra cria tópico v2.

**Saída:** Testes verdes; o negativo prova que a quebra é detectada.

---

- [x] T-05 — Outbox publica no Kafka

**Objetivo:** Eventos do Master chegam ao Kafka de verdade.

**Entradas:** T-02, T-03, `KafkaOutboxPublisher`, `OutboxDispatcher`, `OutboxTopics`, `requirements.md` 1.1

**Passos:**
1. `KafkaOutboxPublisher` real sobre o Messaging, com chave `InstrumentId` e serialização Avro. `LoggingOutboxPublisher` continua para testes.
2. Falha de publicação deixa a mensagem na outbox para a próxima volta (comportamento atual).
3. Habilitar no compose (`Master:Kafka:Enabled`).
4. Teste de integração: lote do CDB → `instrument.created` lido do Kafka e desserializado.

**Saída:** Critério 1.7 (primeiro item, parte do `instrument.created`) verde.

---

- [x] T-06 — Candidate pelo Kafka

**Objetivo:** Normalizer e Master trocam o candidate por tópico, com a inbox ainda disponível.

**Entradas:** T-02, T-03, ADR "Candidate por inbox no PostgreSQL na Fase 0", `CandidateInboxPublisher`, `CandidateInbox` do Master, `design.md` (decisão 2)

**Passos:**
1. `KafkaCandidatePublisher` no Normalizer (chave: identificador preferencial; `EventId` determinístico da Fase 0).
2. Consumidor do candidate no Master com o `CandidateApplier`, idempotente por `EventId`.
3. `Normalizer:CandidateTransport` = `Inbox` | `Kafka`, e a leitura do Master segue a mesma configuração. Compose em Kafka.
4. Rodar os testes de pipeline nos dois transportes.

**Saída:** Pipeline do CDB verde por Kafka e pela inbox.

---

- [x] T-07 — Reprocessamento da DLQ

**Objetivo:** Mensagem envenenada não trava o fluxo e pode ser reprocessada.

**Entradas:** T-02, T-06, `requirements.md` 1.6

**Passos:**
1. Comando `dlq replay <tópico>` (no host dono do consumidor) que republica as mensagens da `.dlq` no tópico original, preservando chave e cabeçalhos.
2. Métrica de tamanho e idade da DLQ (exposta na T-30).
3. Teste: mensagem inválida no tópico do candidate vai para a DLQ, as seguintes são aplicadas, e o replay depois da correção aplica a mensagem.

**Saída:** Critério 1.7 (DLQ) verde.

---

## Grupo 2 — Estado e bootstrap

- [x] T-08 — `instrument.state` no tópico compactado

**Objetivo:** Registro completo por instrumento para consumidores que entram depois.

**Entradas:** T-05, `design.md` (decisão 8), `InstrumentReadProjector`, `requirements.md` §2

**Passos:**
1. Contrato `InstrumentState` (registro completo: `fields` por caminho, aliases, `kind`, `status`, `version`, `isPending`, `heldFields`) e schema Avro.
2. O Master grava o state na outbox na mesma transação de cada versão publicada; Pending não emite.
3. `OutboxTopics` direciona para `im.instrument.state.v1`.
4. Teste: consumidor que lê o state do início reconstrói o mesmo conjunto da Query API.

**Saída:** Critério 2.3 (primeiro item) verde.

---

- [x] T-09 — Comando `publish-state`

**Objetivo:** Republicar o estado atual sem criar versão.

**Entradas:** T-08, `ReprojectCommand` (padrão de comando do Master), `design.md` (decisão 8)

**Passos:**
1. Comando `publish-state` que lê o read model e grava um state por instrumento publicado na outbox, com `EventId` derivado de `InstrumentId` + `version`.
2. Rodar duas vezes não duplica mensagens com o mesmo `EventId` na outbox.
3. Documentar no README do Master.

**Saída:** Teste: tópico de state vazio + `publish-state` → state completo; `version` inalterada.

---

## Grupo 3 — Registry

- [x] T-10 — Tipos do Registry e decisão de escopo no Domain

**Objetivo:** Modelo puro da configuração.

**Entradas:** `design.md` (decisões 10 e 12, Domain), `docs/spec/08-preco-e-fontes.md` (Escopo e ajuste por fonte), `field-policy.v1.json`

**Passos:**
1. Records `SourceProfile`, `SourceTarget` (classes, prefixos de caminho, modo), `SourceMode` (Active, Shadow, Off), `CurationSla`, `RetentionPolicy`. `FieldPolicySet` reaproveita o formato da semente.
2. `ScopeDecider.Decide(profile, kind, path)`: alvo mais específico vence; sem alvo, Off.
3. Padrões do código que reproduzem a Fase 0 (perfil do Inoa com as seis classes em Active, semente de política, inbox de 7 dias).
4. Testes unitários de precedência e dos padrões.

**Saída:** Testes verdes; o padrão do Inoa decide igual à guarda `InScope` da Fase 0 para os samples.

---

- [x] T-11 — Admin.Api: persistência versionada e quatro olhos

**Objetivo:** Guardar configuração com versão, aprovação e auditoria.

**Entradas:** T-10, `design.md` (decisão 9), `requirements.md` §3

**Passos:**
1. Criar `InstrumentManager.Admin.Api` com migrações: `registry_item`, `registry_version`, `registry_audit`.
2. Transições `Draft → PendingApproval → Approved → Active → Superseded` e `Rejected`; uma única versão Active por item.
3. Aprovador diferente do autor, na regra e por constraint.
4. Carga inicial com os padrões da T-10 como versão 1 Active.
5. Testes de integração das transições e do quatro olhos.

**Saída:** Critério 3.6 (quatro olhos) verde no nível de persistência.

---

- [x] T-12 — Admin.Api: endpoints, vigência e eventos

**Objetivo:** Registry operável por API e notificando os hosts.

**Entradas:** T-11, T-05 (Messaging/outbox), `design.md` (decisões 9 e 11), `requirements.md` 3.3 e 7.1

**Passos:**
1. Endpoints: listar itens e versões, obter a Active, propor, enviar para aprovação, aprovar, rejeitar, auditoria.
2. Job que ativa versões aprovadas com `effective_from` vencido.
3. Outbox própria publicando `policy.changed` e `source.registered` em `im.admin.v1` (contratos e schemas Avro novos).
4. Arquivo `.http` com o fluxo propor → aprovar.

**Saída:** Ativar uma versão publica o evento no Kafka; teste de integração cobre.

---

- [x] T-13 — Registry.Client

**Objetivo:** Hosts leem a configuração ativa com fallback seguro.

**Entradas:** T-12, `design.md` (decisão 11)

**Passos:**
1. Biblioteca `InstrumentManager.Registry.Client`: `IRegistryConfig<T>.Current`, carga HTTP no início, cópia local da última versão, reload ao consumir `im.admin.v1`.
2. Fallback: Registry → última carregada → padrão do código, com log e métrica da origem em uso.
3. Testes: Registry fora do ar no início; mudança publicada recarrega.

**Saída:** Critério 3.6 (Admin.Api fora do ar) verde para a biblioteca.

---

- [x] T-14 — Política e retenção vindas do Registry nos hosts

**Objetivo:** Master e Normalizer deixam a semente fixa.

**Entradas:** T-13, `SeededFieldPolicy`, `CandidateInboxRetention`, `design.md` (decisões 10 e 11)

**Passos:**
1. Master usa `FieldPolicySet` do Registry no lugar de `SeededFieldPolicy` (que vira o padrão do código).
2. `Master:CandidateInbox:RetentionDays` passa a vir da `RetentionPolicy`, com o mesmo padrão de 7 dias.
3. Normalizer recebe o `SourceProfile` (o uso é na T-16).
4. Atualizar READMEs e o ADR da candidate inbox (retenção agora no Registry).

**Saída:** Testes da Fase 0 verdes com o Registry e sem ele.

---

- [x] T-15 — Recálculo por mudança de política

**Objetivo:** Mudar a política reflete no cadastro sem reingestão.

**Entradas:** T-14, `Reprojector`, `docs/spec/04-survivorship.md` (caso 13), `design.md` (decisão 14)

**Passos:**
1. Ao receber `policy.changed` de `FieldPolicySet`, o Master recalcula, a partir dos claims gravados, os instrumentos das classes e caminhos afetados, em lotes retomáveis.
2. Só campo com resultado diferente gera `ResolvedField` e `instrument.updated`.
3. Teste: duas fontes sintéticas Active; rebaixar a prioridade de uma e ativar → só os instrumentos onde o vencedor mudou emitem evento.

**Saída:** Critério 3.6 (rebaixar prioridade) verde.

---

## Grupo 4 — Escopo por fonte e Shadow

- [x] T-16 — Normalizer aplica o perfil da fonte

**Objetivo:** A guarda fixa vira configuração.

**Entradas:** T-10, T-14, `InoaMapper` (`InScope`), `CandidateProcessor`, `docs/spec/07-fonte-inoa.md` (Decisões da Fase 0), `design.md` (decisão 12)

**Passos:**
1. Remover `InScope` do `InoaMapper`; manter o "sem mapeamento" para derivativos.
2. `CandidateProcessor` aplica `ScopeDecider` por classe e caminho: Off descarta com motivo e métrica; Shadow marca o claim.
3. Campo opcional `Mode` no claim do candidate (padrão Active) e no schema Avro, compatível para trás.
4. Atualizar `07-fonte-inoa.md` (o escopo deixou de ser fixo).

**Saída:** Critério 4.6 (perfil padrão reproduz a Fase 0) verde.

---

- [x] T-17 — Shadow no Master

**Objetivo:** Comparar uma fonte sem afetar o cadastro.

**Entradas:** T-16, `CandidateApplier`, `SurvivorshipEngine`, `design.md` (decisões 13 e 16), `requirements.md` 4.3

**Passos:**
1. Migração: `claim.mode` (padrão Active) e tabela `shadow_divergence`.
2. Survivorship do registro só com Active. `ShadowComparer` (Domain, puro) roda o engine com os Shadow e devolve a divergência.
3. Divergência gravada, `dq.shadow-divergence-detected` na outbox (contrato e schema Avro novos) e métrica; ausência de campo na fonte Shadow conta como cobertura, não divergência. Nada no read model nem nos eventos do instrumento.
4. Testes com uma fonte sintética do próprio teste: valor diferente → divergência e evento, consulta e eventos do instrumento inalterados; campo ausente → só cobertura; promovida a Active (com aprovação) → concorre a partir da ativação.

**Saída:** Critério 4.6 (promoção a Active) verde; o mecanismo Shadow fica pronto para a Nelogica (T-18).

---

- [x] T-18 — Nelogica como fonte Shadow de cadastro

**Objetivo:** Validar o Shadow com uma fonte real de formato e pobre em campos.

**Entradas:** T-16, T-17, `docs/spec/06-fonte-nelogica.md` (mapa de campos, identidade), `samples/nelogica/instrument.schema-example.json`, `design.md` (decisão 24), `requirements.md` 4.4

**Passos:**
1. `NelogicaMapper` (função pura) com os claims da decisão 24; derivativos com motivo "sem mapeamento"; `lastPrice` ignorado; zero e datas zeradas viram ausentes; `instrumentType` fora da lista vai para quarentena.
2. Identificadores `VENDOR_ID` (fonte nelogica), `ISIN` e `TICKER` para a cascata. Sem match, referência pendente (`CanCreateInstruments = false`).
3. Landing com diretório de entrada por fonte (`data/inbox/inoa`, `data/inbox/nelogica`); o compose passa a montar os dois.
4. Perfil padrão da Nelogica no código: Shadow nas classes da fase no ambiente `Local` e em dev; Off em stag e prod.
5. Fixtures sintéticos em `tests/` a partir do schema: ENBR3F com nome e lote diferentes do Inoa e sem CNPJ; um ticker que não existe no cadastro.
6. Testes do mapper e de integração com os critérios do requisito 4.6.

**Saída:** Critério 4.6 (Nelogica) verde.

---

- [x] T-19 — `reproject --source`

**Objetivo:** Ligar um alvo depois vale para o histórico.

**Entradas:** T-16, `ReprojectCommand`, ADR "Reprocessamento a partir do Landing com a data do lote", `requirements.md` 4.5

**Passos:**
1. Filtro `--source <id>` (e opcional `--since <data>`) no `reproject`.
2. Teste: alvo Off → lote ingerido e descartado; alvo vira Active; `reproject --source` → claims gravados com a data do lote.

**Saída:** Teste verde; README do Master atualizado.

---

## Grupo 5 — Qualidade e curadoria

- [x] T-20 — Contratos `dq.*` estendidos e conflito de identidade

**Objetivo:** Eventos de qualidade carregam o que a curadoria precisa.

**Entradas:** `DqConflictDetected`, `DqResolved`, `IdentityStore` (quarentena), `design.md` (decisões 15 e 16), `docs/spec/09-eventos.md`

**Passos:**
1. Campos opcionais da decisão 16 nos records e nos schemas Avro (`v2.avsc`), com o teste da T-04 verde.
2. O Master preenche `Category = Field`, `Criticality` e `InstrumentKind`.
3. A quarentena de identidade do Normalizer passa a emitir `dq.conflict-detected` com `Category = Identity` por uma outbox própria do Normalizer (ou a do Master, se compartilharem banco; decidir e registrar).
4. Atualizar o catálogo do `09-eventos.md` com os campos novos (os produtores já foram ajustados ao abrir a fase).

**Saída:** Conflito de campo e de identidade aparecem em `im.dq.v1` com categoria.

---

- [x] T-21 — Quality: issues e API de curadoria

**Objetivo:** Conflito vira issue com ciclo de vida.

**Entradas:** T-20, T-17, `design.md` (decisões 15, 16 e 18, Hosts novos), `requirements.md` 5.1, 5.2, 5.4 e 7.2

**Passos:**
1. Criar `InstrumentManager.Quality` (worker + API) com tabelas `issue` e `issue_event`.
2. Consumidor de `im.dq.v1` cria a issue (idempotente por `EventId`; uma issue aberta por instrumento e caminho).
3. API: listar com filtro, detalhe, atribuir, decidir (escolher claim ou informar valor, validade opcional), descartar.
4. Decidir emite `dq.resolved` pela outbox do Quality.
5. Consumidor de `dq.shadow-divergence-detected` alimenta a tabela `shadow_report` (divergências por fonte e caminho, cobertura); API do relatório por fonte. Divergência Shadow não abre issue.
6. Tabela `notification` e API de notificações (listar as do usuário e dos papéis dele, marcar como lida); o uso vem na T-24.
7. Testes de integração do ciclo, da idempotência e do relatório Shadow.

**Saída:** Issue criada a partir do conflito e `dq.resolved` publicado na decisão.

---

- [x] T-22 — Master aplica a decisão de campo

**Objetivo:** A decisão da curadoria chega ao cadastro.

**Entradas:** T-21, `SurvivorshipEngine` (Manual), `KnownSources.Curatorship`, `docs/spec/04-survivorship.md` (casos 3, 4 e 10), `design.md` (decisão 17)

**Passos:**
1. Consumidor de `dq.resolved` (`Category = Field`) grava o claim da curadoria com valor e validade e roda a survivorship do campo.
2. Instrumento Pending resolvido é publicado (`instrument.created` e `state`).
3. Job de expiração: override vencido volta ao cálculo normal e emite evento se o valor mudar.
4. Teste ponta a ponta: CDB novo com 110% e 112% → Pending → issue → decisão 110% → publicado com outcome Manual; expirada a validade, volta ao cálculo.

**Saída:** Critérios 5.8 (primeiro item) e 5.7 verdes.

---

- [x] T-23 — Normalizer aplica a decisão de identidade

**Objetivo:** Conflito de identidade resolvido sem mescla automática.

**Entradas:** T-21, `IdentityStore`, `docs/spec/03-identidade.md`, `design.md` (decisão 16)

**Passos:**
1. Consumidor de `dq.resolved` (`Category = Identity`): atribuir o alias ao `TargetInstrumentId` (fechando a vigência do anterior) ou descartar.
2. O item da quarentena é marcado resolvido com a referência da issue.
3. Teste: conflito injetado → issue → atribuição → próxima ingestão resolve para o instrumento escolhido.

**Saída:** Teste verde; nenhuma mescla sem decisão.

---

- [x] T-24 — SLA, escalonamento e frescor por fonte

**Objetivo:** Issue parada e fonte atrasada viram alerta.

**Entradas:** T-21, T-13, `design.md` (decisão 18; padrões de SLA e frescor em Riscos e aberturas), `docs/spec/04-survivorship.md` (SLA de curadoria), `requirements.md` 5.3

**Passos:**
1. `SlaEvaluator` (Domain, puro) e job periódico no Quality que registra a etapa atingida e chama `INotifier`, que grava a notificação para os destinatários da etapa (design, Riscos e aberturas). Sem chat nem e-mail. Padrões do código: a tabela do design; prazos, etapas e destinatários configuráveis pela `CurationSla`.
2. SLA de frescor por fonte no perfil (padrão do Inoa: 26 h em dia útil); o job abre issue `SourceFreshness` quando o último lote passa do prazo (uma aberta por fonte).
3. Métricas de issues por etapa e de fontes atrasadas, para as regras do Grafana (T-30).
4. Testes com `TimeProvider` fixo: etapas de escalonamento com as notificações esperadas e issue de frescor.

**Saída:** Critérios 5.8 (escalonamento e frescor) verdes.

---

## Grupo 6 — Retenção

- [x] T-25 — Landing marca mudança cadastral

**Objetivo:** Saber quais lotes mudaram o cadastro.

**Entradas:** `InoaNormalizer.CadastralHash`, `RawBatchStore`, `docs/spec/07-fonte-inoa.md` (achado 9), `design.md` (decisão 19)

**Passos:**
1. Migração: `raw_batches.cadastral_hash` e `cadastral_change`.
2. O Landing calcula o hash pelo mapper da fonte e compara com o último lote da mesma chave.
3. Testes: mesmo payload com só `lastPrice` diferente → sem mudança; `description` diferente → mudança.

**Saída:** Testes verdes; lotes antigos ficam com a flag nula (tratados como mudança na retenção).

---

- [x] T-26 — Retenção por fonte

**Objetivo:** Armazenamento com prazo, sem perder auditoria.

**Entradas:** T-25, T-14, `RetentionPolicy`, `CandidateInboxCleaner`, `design.md` (decisão 19 e o parágrafo de retenção em Riscos e aberturas), `requirements.md` §6

**Passos:**
1. `RetentionDecider` (Domain, puro): lote + política + referências → manter ou apagar.
2. Job no Landing que apaga objeto e linha dos lotes vencidos, preservando o último de cada chave e os referenciados por claim de `ResolvedField` vigente. Prazos por fonte vindos da `RetentionPolicy`; padrão do código de 24 meses (com mudança cadastral) e 30 dias (sem).
3. Limpeza da `outbox` publicada pelo prazo da política; a da `candidate_inbox` já vem da T-14.
4. Testes com prazos curtos e `TimeProvider` fixo.

**Saída:** Critério 6.4 verde.

---

## Grupo 7 — Segurança e audiência

- [x] T-27 — Autenticação, audiência e papéis nas APIs

**Objetivo:** Nenhuma API aberta, parceiro previsto desde já.

**Entradas:** ADR "Uso interno, aberto a parceiros por desenho", `docs/spec/11-solucao-e-acesso.md`, `design.md` (decisão 21), `requirements.md` §8

**Passos:**
1. JWT Bearer em Query API, Admin.Api e Quality; claim de audiência (`internal` ou `partner:<id>`) e papéis `reader`, `curator`, `approver`, `admin`.
2. Políticas de autorização por endpoint (aprovar exige `approver`; decidir issue exige `curator`).
3. Configuração por ambiente: Amazon Cognito (user pool com os papéis como grupos; app clients com client credentials entre serviços) em dev, stag e prod; emissor local de tokens com usuários fixos só no ambiente `Local` (testes e compose). Documentar no README.
4. Testes: `401` sem credencial, `403` sem papel, audiência `partner` sem acesso às APIs internas.

**Saída:** Critério 8.3 verde; `.http` e roteiros atualizados com token.

---

## Grupo 8 — Admin.Web

- [x] T-28 — Admin.Web: fila e decisão de curadoria

**Objetivo:** Curador resolve conflito pela interface.

**Entradas:** T-21, T-22, T-27, `design.md` (decisão 22), `requirements.md` 7.3

**Passos:**
1. Criar `src/InstrumentManager.Admin.Web` com Vite, React e TypeScript; login pelo Cognito (OIDC) nos ambientes e pelo emissor local no compose.
2. Tela da fila (filtros por categoria, criticidade e SLA) e tela de detalhe (claims em disputa, escolher claim ou informar valor, validade, descartar).
3. Central de notificações no cabeçalho: contador de não lidas, lista, marcar como lida.
4. Testes de componente com Vitest.
5. Serviço no compose.

**Saída:** Critério 7.4 (curadoria pela Web) verificado no compose.

---

- [x] T-29 — Admin.Web: perfil da fonte e aprovações

**Objetivo:** Mudar modo de fonte com quatro olhos pela interface.

**Entradas:** T-12, T-28, `design.md` (decisão 22), `requirements.md` 7.3

**Passos:**
1. Tela do perfil da fonte: alvos e modo, propor mudança com motivo, e o relatório Shadow da fonte (divergências por caminho e cobertura).
2. Tela de aprovações pendentes: aprovar ou rejeitar com motivo; autor não vê o botão de aprovar a própria mudança.
3. Testes de componente com Vitest.

**Saída:** Critério 7.4 (mudança de modo proposta e aprovada por usuários diferentes) verificado no compose.

---

- [x] T-29a — Diário de eventos e tela Eventos

**Objetivo:** O admin vê na Admin.Web o que aconteceu: mudanças do Registry, lotes normalizados (com o que o escopo barrou), conflitos e decisões, e mudanças de instrumento.

**Entradas:** T-12, T-16, T-21, T-29, `design.md` (decisões 25 e 26), `docs/spec/09-eventos.md`

**Passos:**
1. Contrato `ingest.batch-normalized` (`IngestBatchNormalized`, `Schemas/ingest.batch-normalized/v1.avsc`, `Topics.Ingest = im.ingest.v1`) no catálogo Avro; tópico e DLQ no `ops/kafka/create-topics.sh`; `09-eventos.md` atualizado.
2. Normalizer: o `CandidateProcessor` devolve o resumo do lote; o ack grava `normalizer_processed` e a linha da `normalizer_outbox` na mesma transação, só no primeiro ack do lote.
3. Admin.Api: consumidores dos quatro tópicos gravando em `admin_event_log` (dedupe por `EventId`), limpeza por retenção e `GET /events` (papel `admin`) juntando o diário e a `registry_audit`, com filtros e cursor.
4. Admin.Web: tela Eventos (menu do admin) com lista, filtros, resumo legível por tipo e o JSON do evento.
5. Testes: resumo do lote (unidade), ack com outbox (integração), diário e endpoint (integração com Kafka), tela (Vitest).

**Saída:** No compose, aprovar Off para o Inoa e soltar um CDB mostra, na tela Eventos, a aprovação, a ativação (`source.registered`) e o lote com o item barrado por `ScopeOff`.

---

- [x] T-29b — Ajustes da Admin.Web depois do primeiro roteiro

**Objetivo:** Fazer pela tela o que o roteiro pedia pela API e corrigir o que confundiu no teste.

**Entradas:** T-28, T-29, `design.md` (decisão 27)

**Passos:**
1. Proposta de perfil com vigência opcional ("Passa a valer em"); o histórico de versões sobe para logo depois do perfil vigente.
2. Seletor de tema claro, escuro ou do sistema no cabeçalho, guardado no `localStorage`.
3. `dq.conflict-detected` v3 com `InstrumentName` opcional (Master e Normalizer preenchem); Quality grava e devolve; fila e detalhe mostram o nome. Notificações com texto em português.
4. Aviso de valor implausível ao informar valor numérico, com confirmação explícita.
5. Testes de componente e de contrato (compatibilidade do v3).

**Saída:** Roteiro de agendamento e cancelamento da versão agendada feito só pela tela; fila mostra o nome do instrumento.

---

## Grupo 9 — Observabilidade

- [ ] T-30 — OpenTelemetry, Grafana e alertas

**Objetivo:** Ver o lote atravessar o sistema e medir confiança.

**Entradas:** T-01, T-02, T-24, `design.md` (decisão 23), `requirements.md` §9, `docs/spec/14-checklist.md` (Operação)

**Passos:**
1. OpenTelemetry (traces e métricas) em todos os hosts, exportando para o coletor do compose; contexto propagado pelos cabeçalhos do Kafka; `CorrelationId` como atributo.
2. Métricas do requisito 9.2.
3. Coletor exportando para o Prometheus; Prometheus e Grafana no compose.
4. Em `ops/grafana/`: painéis (fontes, curadoria, Shadow, Kafka e DLQ) e regras de alerta do requisito 9.3, provisionados por arquivo.
5. Teste de integração verifica os atributos do trace com um exportador em memória; a regra de alerta de SLA é verificada no compose com prazo curto.

**Saída:** Critérios 9.4 verdes.

---

## Grupo 10 — Fechamento

- [ ] T-31 — Compose completo e roteiro do README

**Objetivo:** Fase 1 inteira roda localmente com um roteiro reproduzível.

**Entradas:** todas as anteriores, README da solução, `docker-compose.yml`

**Passos:**
1. Compose com todos os hosts novos (Admin.Api, Quality, Admin.Web) e dependências.
2. README: roteiro de curadoria (conflito → decisão na Web → Query API), de Shadow com a Nelogica (fixture no `data/inbox/nelogica` → relatório Shadow na Web), de mudança de política com aprovação, de alertas (notificação na Web e regra no Grafana) e de bootstrap pelo tópico de estado (`publish-state`).
3. Coleção `.http` atualizada.

**Saída:** Roteiro executado do zero (`down -v` + `up`) sem passos manuais fora do README.

---

- [ ] T-32 — Critérios de saída e docs/spec

**Objetivo:** Validar a seção 10 do `requirements.md` e fechar a documentação.

**Entradas:** `requirements.md` §10, `design.md` (Riscos e aberturas), `docs/spec/`

**Passos:**
1. Teste ponta a ponta por critério de saída que ainda não tenha cobertura direta.
2. Atualizar `docs/spec/` com o que a implementação fixou (Registry, escopo, Shadow, Nelogica, Quality, Avro, Cognito, Grafana) e o `14-checklist.md`.
3. Atualizar o roadmap (`12-fluxo-e-roadmap.md`) com o status da Fase 1 e as aberturas que sobraram.

**Saída:** Suíte completa verde; docs coerentes com o código.
