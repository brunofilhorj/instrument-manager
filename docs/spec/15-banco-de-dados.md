# Banco de dados

Dicionário das tabelas físicas: o que cada uma guarda, quem grava, quem lê, com o que se relaciona e por quê. O modelo conceitual está em `02-modelo.md`.

A definição exata (colunas, constraints e índices) é a migração `V001` de cada serviço, indicada em cada seção. Mudou uma tabela na migração, atualize este arquivo.

Os diagramas são SVG gerados dos `.mmd` em `docs/diagrams/banco-de-dados/`. São imagens porque as linhas retas com cantos arredondados dependem da versão 13 do Mermaid, e cada visualizador traz a sua. Mudou um `.mmd`, gere os SVG de novo:

```bash
for f in docs/diagrams/banco-de-dados/*.mmd; do npx -y mermaid@13.0.0 render "$f" --format svg > "${f%.mmd}.svg"; done
```

## Visão geral

Há um PostgreSQL só (`instrument_manager` no compose). Cada serviço (módulo) é dono das suas tabelas e aplica a própria migração, mesmo rodando com outros na mesma aplicação (`worker` ou `api`). O caminho principal do dado:

![Caminho do dado, do lote recebido à Query API](../diagrams/banco-de-dados/01-visao-geral.svg)

As linhas tracejadas são eventos ou configuração. A configuração do Registry vale também para Landing, Master, Quality e Enrichment.

### Por que há poucas chaves estrangeiras

- **Dentro do serviço**, a relação costuma ser chave estrangeira.
- **Entre serviços**, a ligação é por valor e viaja em evento, para que cada um possa ir para um banco próprio. A integridade vem da entrega ao menos uma vez com deduplicação por `event_id`.
- **Exceção:** `claim`, `resolved_field` e `shadow_divergence` (Master) têm chave estrangeira para `instrument` (Normalizer). Por isso o Master espera as migrações de Landing e Normalizer antes de aplicar a dele.

### Acesso a tabela de outro serviço

O banco compartilhado permite estas leituras e escritas diretas. São acoplamentos a resolver se os bancos forem separados:

| Quem | Tabela | Para quê |
| --- | --- | --- |
| Normalizer | `raw_batches` | Achar os lotes ainda não normalizados. |
| Normalizer | `candidate_inbox` | Entregar o candidate ao Master, no transporte `Inbox`. A tabela é da migração do Normalizer; o Master a lê, marca e limpa. |
| Master | `instrument` | Ler o cabeçalho e **atualizar o `status`**. |
| Master | `security`, `instrument_aliases`, `instrument_current_line` | Montar a projeção de leitura e a proveniência. |
| Master | `quarantine` | Saber que ticker o curador já aceitou, para os claims antigos saírem da survivorship. |
| Landing | `claim`, `resolved_field` | Não apagar, na retenção, o lote que sustenta um valor vigente. |
| Quality | `raw_batches` | Medir o frescor da fonte pelo último lote. |
| Query API | `instrument_read*`, `enrichment_read` | São os modelos de leitura, feitos para ela. |

### Padrões que se repetem

| Padrão | Tabelas | Por quê |
| --- | --- | --- |
| Outbox | `outbox`, `normalizer_outbox`, `quality_outbox`, `enrichment_outbox`, `admin_outbox` | O evento é gravado na mesma transação da mudança e publicado depois no Kafka. Assim não há mudança sem evento, nem evento sem mudança. `published_at` nulo é pendente. |
| Eventos já consumidos | `applied_dq_resolved`, `normalizer_applied_dq_resolved`, `quality_consumed_event`, `enrichment_consumed_event` | O Kafka pode reentregar. O `event_id` já visto não aplica de novo. |
| Diário de migração | `schema_migrations` (identidade), `normalizer_schema_migrations`, `landing_schema_migrations`, `master_schema_migrations`, `quality_schema_migrations`, `enrichment_schema_migrations`, `admin_schema_migrations` | Versão e checksum aplicados por cada serviço. |

O prefixo do serviço nas outboxes e nas tabelas de deduplicação evita colisão de nome no banco compartilhado.

Colunas comuns: `correlation_id` liga os eventos de uma mesma origem (em geral, o lote do Landing), `causation_id` é o evento que causou este, e `trace_parent` continua o trace entre processos.

## Landing

Migração: `src/InstrumentManager.Landing/Persistence/LandingMigrationV001.cs`.

| Tabela | O que guarda e por quê | Grava | Lê |
| --- | --- | --- | --- |
| `raw_batches` | Índice dos lotes recebidos: fonte, formato, hash, tamanho e `object_uri`. O payload fica no armazenamento de objetos, não na linha. `cadastral_change` diz se o cadastro mudou em relação ao lote anterior e define a retenção. | Landing | Landing, Normalizer, Quality |

O `batch_id` é o fio da rastreabilidade: aparece, sem chave estrangeira, em `normalizer_processed`, `normalizer_attempt`, `claim` e `enrichment_item`. Não há chave porque a retenção apaga lotes, e o claim que veio deles fica.

## Normalizer: identidade

Migração: `src/InstrumentManager.Normalizer/Persistence/IdentityMigrationV001.cs`. Regras em `03-identidade.md`.

![Tabelas de identidade do Normalizer](../diagrams/banco-de-dados/02-identidade.svg)

Linha contínua é chave estrangeira; tracejada é ligação por valor. Vale para todos os diagramas abaixo.

| Tabela | O que guarda e por quê | Grava | Lê |
| --- | --- | --- | --- |
| `security` | O papel, um por ISIN. Existe separado porque ENBR3 e ENBR3F são linhas diferentes do mesmo papel. | Normalizer | Normalizer, Master |
| `instrument` | A linha negociável e o nosso `instrument_id`. É a raiz de quase tudo. `security_id` é opcional: boa parte da renda fixa não tem papel. | Normalizer cria; Master atualiza `status` | Normalizer, Master |
| `instrument_aliases` | De/para de qualquer código externo para o `instrument_id`, com vigência. Índices únicos parciais impedem dois donos vigentes do mesmo código; o ISIN fica de fora, por ser compartilhado. | Normalizer | Normalizer, Master |
| `instrument_current_line` | Que linha da fonte alimenta o cadastro, uma por instrumento e fonte. Evita que uma linha antiga reenviada sobrescreva o cadastro. | Normalizer | Normalizer, Master |
| `quarantine` | Linha cujos identificadores apontam para instrumentos em conflito, e a decisão do curador. `issue_id` é a issue do Quality que a resolveu; `target_instrument_id`, o instrumento escolhido. | Normalizer | Normalizer, Master |
| `pending_references` | Item que cita um instrumento que ainda não existe. Gravar um alias que está em `alias_keys` soma em `marks`, e o item é tentado de novo. Vencido o prazo, o obrigatório abre issue e continua esperando; o opcional é apagado. | Normalizer | Normalizer |
| `normalizer_outbox` | Outbox do Normalizer: conflito de identidade, resumo do lote e item de enriquecimento recebido. O candidate não passa por ela. | Normalizer | Normalizer |
| `normalizer_applied_dq_resolved` | Decisões de identidade já aplicadas. | Normalizer | Normalizer |

`issuer_id`, `asset_id` e `underlying_ref` ainda não apontam para tabela alguma: `Issuer` e `Asset` existem só no modelo conceitual. `asset_id` e `underlying_ref` não são preenchidos hoje.

## Normalizer: processamento

Migração: `src/InstrumentManager.Normalizer/Persistence/NormalizerMigrationV001.cs`. Sem chave estrangeira.

| Tabela | O que guarda e por quê | Grava | Lê |
| --- | --- | --- | --- |
| `normalizer_processed` | Lotes já normalizados. Lote de `raw_batches` ausente daqui está pendente. | Normalizer | Normalizer |
| `normalizer_attempt` | Falhas do lote e a hora da próxima tentativa. Só existe enquanto ele falha; sem `next_attempt_at`, o lote está em quarentena. Não confundir com `quarantine`, que é de identidade. | Normalizer | Normalizer |
| `candidate_inbox` | Candidates para o Master. No transporte `Inbox`, é a fila entre os dois. No `Kafka`, usado no compose, guarda só o que já foi aplicado, para deduplicar por `event_id`. | Normalizer (fila), Master (aplicados) | Master |

## Master

Migração: `src/InstrumentManager.Master/Persistence/MasterMigrationV001.cs`. Regras em `04-survivorship.md`.

![Tabelas do Master](../diagrams/banco-de-dados/03-master.svg)

| Tabela | O que guarda e por quê | Grava | Lê |
| --- | --- | --- | --- |
| `claim` | O que cada fonte disse sobre cada campo, e quando. Um gatilho proíbe alterar ou apagar: correção é linha nova. É o que permite explicar e recalcular qualquer valor. | Master | Master, Landing |
| `resolved_field` | O valor escolhido pela survivorship, com histórico em dois relógios. `winning_claim_id` diz qual claim venceu, e por ele se chega à fonte e ao lote. Só uma linha aberta (`valid_to` nulo) por campo. | Master | Master, Landing |
| `shadow_divergence` | Onde uma fonte em modo Shadow mudaria o valor. Nenhum serviço lê esta tabela hoje: a tela usa `shadow_report`, do Quality, alimentada pelo evento. | Master | — |
| `instrument_read` | Cabeçalho do modelo de leitura, com o resumo usado na listagem, a versão e os campos retidos (`held_paths`). | Master | Query API, Master |
| `instrument_read_field` | Cópia do histórico de `resolved_field`, para consulta com `asOf`. | Master | Query API, Master |
| `instrument_read_alias` | Cópia dos aliases, para a consulta por código externo. | Master | Query API, Master |
| `field_policy_recalculation` | Andamento do recálculo quando muda a política de campo. `last_instrument_id` permite retomar de onde parou. `policy_version` é a versão do item `FieldPolicySet` no Registry. | Master | Master |
| `outbox` | Outbox do Master: eventos e estado do instrumento, conflito de campo e divergência Shadow. | Master | Master |
| `applied_dq_resolved` | Decisões de campo já aplicadas, para não gravar outro claim da curadoria. | Master | Master |

As tabelas `instrument_read*` são refeitas por instrumento, na mesma transação da mudança. Não têm chave estrangeira para o modelo de escrita, para que a leitura possa ser separada.

## Quality

Migração: `src/InstrumentManager.Quality/Persistence/QualityMigrationV001.cs`.

![Tabelas do Quality](../diagrams/banco-de-dados/04-quality.svg)

| Tabela | O que guarda e por quê | Grava | Lê |
| --- | --- | --- | --- |
| `issue` | O que espera decisão humana, e a decisão. Só uma aberta por `instrument_id` e `path`. | Quality | Quality |
| `issue_event` | Histórico da issue: quem abriu, assumiu, escalou e resolveu. | Quality | Quality |
| `notification` | Avisos do SLA, para um usuário ou um papel, nunca os dois. | Quality | Quality |
| `shadow_report` | Divergências Shadow recebidas por evento, para o relatório por fonte. Não abre issue. | Quality | Quality |
| `quality_outbox` | Outbox do Quality: a decisão (`dq.resolved`), que Normalizer, Master ou Enrichment aplica. | Quality | Quality |
| `quality_consumed_event` | Eventos de `im.dq.v1` já tratados. | Quality | Quality |

`issue.instrument_id` é texto, e não chave, porque o conteúdo depende da categoria:

| `category` | `instrument_id` | `path` | Origem |
| --- | --- | --- | --- |
| `Field` | O instrumento | O campo | Master |
| `Identity` | O primeiro instrumento do conflito (sem nenhum, o `quarantine_id`) | `identity` | Normalizer (`quarantine`) |
| `PendingReference` | A chave do item pendente | `pendingReference` | Normalizer (`pending_references`) |
| `EnrichmentApproval` | A chave do item | O tipo de enriquecimento | Enrichment (`enrichment_item`) |
| `SourceFreshness` | A fonte | `freshness` | Job de SLA do próprio Quality |

Descartar uma issue `SourceFreshness` com a fonte ainda atrasada vale até ela enviar outro lote: a mesma parada não abre issue de novo. O alerta de fonte atrasada do Grafana continua ativo, porque mede o atraso, não a issue.

## Enrichment

Migração: `src/InstrumentManager.Enrichment/Persistence/EnrichmentMigrationV001.cs`. Sem chave estrangeira.

![Tabelas do Enrichment](../diagrams/banco-de-dados/05-enrichment.svg)

| Tabela | O que guarda e por quê | Grava | Lê |
| --- | --- | --- | --- |
| `enrichment_item` | Cada item recebido, com validação, estado, política aplicada e decisão. É o histórico da esteira. Só um item por chave (`source_id`, `type`, `item_key`) espera aprovação por vez. | Enrichment | Enrichment |
| `enrichment_read` | Conteúdo vigente das facetas, uma linha por instrumento citado. Atende o `include=`. | Enrichment | Query API |
| `enrichment_outbox` | Outbox do Enrichment: item aplicado ou rejeitado, pedido de aprovação e, para destino claims, o candidate que vai ao Master. | Enrichment | Enrichment |
| `enrichment_consumed_event` | Eventos já tratados. | Enrichment | Enrichment |

O tipo com destino `Claims`, como `instrumentAttributes`, não usa `enrichment_read`: depois de aprovado vira `claim` e concorre com as outras fontes.

## Admin (Registry)

Migração: `src/InstrumentManager.Admin.Api/Persistence/AdminMigrationV001.cs`. Regras em `10-infra-e-configuracao.md`.

![Tabelas do Registry](../diagrams/banco-de-dados/06-admin.svg)

| Tabela | O que guarda e por quê | Grava | Lê |
| --- | --- | --- | --- |
| `registry_item` | O que é configurável, por tipo e chave: `SourceProfile`/`inoa`, `EnrichmentType`/`instrumentAttributes`, `FieldPolicySet`/`default`. | Admin.Api | Admin.Api |
| `registry_version` | O conteúdo de cada versão, com autor, aprovador e vigência. O banco garante uma só `Active` por item e aprovador diferente do autor. | Admin.Api | Admin.Api |
| `registry_audit` | Quem fez o quê em cada versão. Nunca é apagada. | Admin.Api | Admin.Api |
| `admin_outbox` | Outbox do Admin: versão que passou a valer. | Admin.Api | Admin.Api |
| `admin_event_log` | Cópia dos eventos do Kafka para a tela Eventos. É visão de operação, não auditoria. | Admin.Api | Admin.Api |

Os outros serviços não leem estas tabelas: recebem a configuração pela API e pelo tópico `im.admin.v1`. A ligação é por valor: o `source_id` das outras tabelas é a chave do `SourceProfile`, e o `type` de `enrichment_item`, a do `EnrichmentType`.

## Limpeza

| Tabela | Quando a linha sai |
| --- | --- |
| `raw_batches` | Pela `RetentionPolicy`, por fonte, menos o lote que sustenta um valor vigente. |
| `candidate_inbox` | Aplicada há mais de `CandidateInboxDays` (padrão 7). |
| `outbox` | Publicada há mais de `OutboxDays` (padrão 0, que guarda tudo). |
| `admin_event_log` | Depois de `Admin:EventLog:RetentionDays` (padrão 30). |
| `normalizer_attempt` | Quando o lote é processado ou alguém pede nova tentativa. |
| `pending_references` | Quando o item é resolvido ou descartado, ou vence sendo opcional. |
| `enrichment_read`, `instrument_read_field`, `instrument_read_alias` | Substituídas a cada atualização. |

As demais não têm limpeza. Isso inclui as outras quatro outboxes e as tabelas de eventos já consumidos, que crescem sem limite.
