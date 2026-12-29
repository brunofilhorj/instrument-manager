# Infra e configuração

## O que é o Landing

É a caixa de entrada do sistema. Toda mensagem de uma fonte é gravada, exatamente como chegou, antes de qualquer interpretação, com hash, fonte e horário. Nada é alterado depois. Isso dá três coisas: **auditoria** (o que a fonte realmente enviou), **depuração** (por que um valor ficou assim) e **reprocessamento** (se um mapeamento ou uma política mudar, o sistema reaplica sobre o histórico sem pedir de novo ao fornecedor). Na AWS, é um bucket S3.

Retenção (Fase 1, `RetentionPolicy` do Registry): por fonte, 24 meses para lote com mudança cadastral e 30 dias para os demais, igual para o Inoa e a Nelogica. Fonte sem entrada própria usa `DefaultRetention`, que é obrigatório e começa com os mesmos prazos; lote sem hash cadastral conta como mudança. Quem apaga é o job de retenção do Landing, também na AWS, porque ele preserva o último lote de cada chave e os citados por claim vigente, o que um lifecycle por idade não sabe fazer. No S3, o lifecycle só muda a classe de armazenamento, nunca expira o objeto. Amostragem do bruto de preço fica adiada até haver fonte real com volume conhecido.

### Onde o payload fica

`<Host>:RawStorage` escolhe o destino no Landing, no Normalizer e no Master (que só lê no `reproject`): `Disk` (padrão, com `<Host>:StoragePath`) ou `S3`. Na aplicação `worker`, as chaves são uma vez só, em `Shared` (`Shared:RawStorage`, `Shared:S3:Bucket`). Módulos separados precisam apontar para o mesmo lugar. Valor inválido ou incompleto impede a subida do Landing e do Normalizer e faz o `reproject` falhar.

| Chave | Uso |
| --- | --- |
| `<Host>:S3:Bucket` | Nome do bucket, sem `s3://` nem prefixo. Obrigatório com `S3`. |
| `<Host>:S3:Region` | Opcional. Sem ela, vale a região da cadeia do SDK (`AWS_REGION`). |
| `<Host>:S3:ServiceUrl` | Só para um S3 local, como o LocalStack. |

- **Chave do objeto.** `s3://<bucket>/<hash>`, igual ao disco. Fonte, lote e horário ficam em `raw_batches`. Conteúdo repetido é um objeto só (ADR "Payload bruto endereçado pelo hash").
- **Imutável.** A gravação é condicional (`If-None-Match: *`), com o SHA-256 conferido pelo S3. Se o objeto já existe, o host lê e confere os bytes. A leitura sempre confere o hash.
- **Credenciais.** Só a cadeia padrão do SDK; no EKS, a role do pod (IRSA ou Pod Identity). Nenhuma chave entra na configuração.
- **Permissões.** Landing: `s3:PutObject`, `s3:GetObject` e `s3:DeleteObject`. Normalizer e Master: `s3:GetObject`. Os três precisam de `s3:ListBucket` para objeto ausente responder 404 em vez de 403. Como rodam no `worker`, a role dele leva a soma; a `api` e a `web` não acessam o bucket. Com chave KMS própria: `kms:GenerateDataKey` e `kms:Decrypt` no Landing, `kms:Decrypt` nos outros.
- **Versionamento do bucket.** Se estiver ligado, a limpeza só cria um marcador de exclusão; é preciso expirar as versões não correntes para a retenção valer.
- **Trocar de destino não move o que já foi gravado.** `raw_batches` guarda a URI completa, e o host recusa URI de outro destino.

## Infraestrutura na AWS

| Necessidade | Serviço sugerido | Observação |
| --- | --- | --- |
| Barramento de eventos | Amazon MSK (Kafka) | Tópicos `im.*`. Serverless ou provisionado, conforme o volume. |
| Schema Registry | Confluent Schema Registry | Junto do MSK. Contratos em Avro com compatibilidade backward por subject (ver a regra anterior à produção em `09-eventos.md`). Roda igual no compose local. |
| Banco relacional | Aurora PostgreSQL | Master, Quality, CorporateActions, RelatedProducts e Admin. Outbox na mesma transação. |
| Preços | Aurora PostgreSQL com partições por tempo | A extensão TimescaleDB não está disponível no RDS/Aurora. Como o preço pode ter atraso, o particionamento resolve. |
| Cache | Amazon ElastiCache (Redis ou Valkey) | Último preço, hash cadastral e backplane do SignalR. |
| Busca | Amazon OpenSearch Service | Read model da Query API. |
| Landing | Amazon S3 | Objeto endereçado pelo hash do conteúdo; lifecycle só para classe de armazenamento; criptografia com KMS. |
| Outras entradas | Amazon MQ (RabbitMQ) e SQS | Adaptadores do contrato IInstrumentSource. |
| Computação | EKS | Três Deployments: `worker`, `api` e `web` (ver `11-solucao-e-acesso.md`). Imagens no ECR, uma por aplicação, publicadas pelo workflow `deploy.yml`. |
| Entrada HTTP | ALB; API Gateway se houver parceiros | O ALB aceita WebSocket para o Streaming Gateway. |
| Segredos e identidade | Secrets Manager, IAM e Amazon Cognito | Credenciais das fontes. Cognito em dev, stag e prod: user pool para pessoas (papéis como grupos) e client credentials para serviços e parceiros. Testes locais usam um emissor local de tokens. |
| Observabilidade | OpenTelemetry, Prometheus e Grafana | Métricas no Prometheus; painéis e regras de alerta do Grafana versionados em `ops/grafana/`. Traces no backend que a empresa usar (X-Ray ou outro); no compose, um Jaeger local. O contexto W3C vai nos cabeçalhos do Kafka e, nas passagens por tabela, na coluna `trace_parent`. Na AWS, a instância de Grafana e Prometheus da empresa. |
| Alertas da curadoria | Notificações na Admin.Web e alertas no Grafana | Escalonamento de SLA e fonte atrasada. Sem chat nem e-mail na Fase 1. |

## O que é configurável

| Item | Onde | Como |
| --- | --- | --- |
| Escopo da fonte: alvos, modo (Active, Shadow, Off), se cria instrumento e SLA de frescor | Registry (`SourceProfile`, chave = `SourceId`) | Por classe e por prefixo de caminho ou tipo de enriquecimento, nunca os dois no mesmo alvo. Na Admin.Web, em Fontes. |
| Campos críticos e grupos | Registry (`FieldPolicySet/default`) | Por classe de ativo e por caminho. O padrão vem no código (`field-policy.v1.json`); a proposta vai pela Admin.Api. |
| Ordem de fontes, MaxAge, tolerância e confiança mínima | Registry (`FieldPolicySet/default`) | Por campo e por fonte. |
| SLA de curadoria | Registry (`CurationSla/default`) | Por criticidade e classe, com etapas de escalonamento (aviso, responsável, alerta) e destinatários. |
| Retenção do Landing, da `candidate_inbox` e da outbox | Registry (`RetentionPolicy/default`) | Por fonte, separando lote com e sem mudança cadastral. |
| Tipos de enriquecimento | Registry (`EnrichmentType`, chave = nome do tipo) | Schema do conteúdo e versão, forma, destino, criticidade e audiências. |
| Tabelas de tradução (instrumentType, exchange, status) | Registry (fase futura) | Versionadas; mudar uma tabela reprocessa o que foi para quarentena. Na Fase 1 continuam no código dos mapeadores. |
| Aprovação de enriquecimento | Registry (`EnrichmentPolicy`, chave = nome do tipo) | Por tipo, fonte e classe: `Automatic`, `ManualOnException` ou `Manual`. |
| Limiares e seleção de preço | Registry (`PriceThresholds` e `PriceSelectionPolicy`, Fase 2.2) | Por classe e tipo de preço; inclui os limiares de divergência. |
| Definições de produto | Registry (`ProductDefinition`, Fase 2.3) | Schemas dos termos e condições, e papéis dos componentes. |

Regras: configuração versionada, com auditoria e aprovação, e vigência futura opcional. Uma mudança de política emite `policy.changed` e dispara recálculo em lote. Os padrões seguros no código valem se o Registry estiver indisponível.

### Persistência do Registry (Fase 1)

Decidido na implementação do Admin.Api (`.kiro/specs/fase-1-confianca`, T-11):

- **Itens e chaves.** Um item por tipo e chave. O `SourceProfile` usa o `SourceId` como chave, e o conteúdo precisa trazer o mesmo `sourceId`. `EnrichmentType` e `EnrichmentPolicy` usam o nome do tipo, igual ao `name` e ao `type` do conteúdo. `FieldPolicySet`, `CurationSla` e `RetentionPolicy` têm um item só, com a chave `default`.
- **Todo tipo passa por aprovação.** O requisito exige quatro olhos para política de campo e modo de fonte; para não ter dois fluxos, todas as versões seguem `Draft → PendingApproval → Approved → Active → Superseded` (ou `Rejected`).
- **Quatro olhos na revisão inteira.** Quem propôs não aprova nem rejeita. A comparação ignora caixa e espaços, na API e na constraint `ck_registry_version_four_eyes`. A rejeição exige motivo.
- **Uma Active por item**, garantida por índice único parcial. Ativar trava o item e passa a Active anterior para Superseded na mesma transação.
- **Versão agendada mais antiga é cancelada.** Quando uma versão entra em vigor, as Approved de número menor que ainda esperavam o `effective_from` vão para Superseded na mesma transação, com o motivo na auditoria. Elas foram escritas sem conhecer a mais nova e a desfariam. O cancelamento acontece na ativação, não na aprovação: duas agendadas em sequência continuam valendo, cada uma na sua data. A agendada de número maior permanece. Quem ainda quiser a mudança cancelada propõe de novo.
- **Conteúdo validado pelo Domain.** Uma versão só é gravada se o JSON desserializar no tipo do Domain (que valida as próprias invariantes), para que os hosts nunca recebam configuração que não conseguem carregar.
- **Carga inicial.** Na subida, cada item que ainda não existe ganha a versão 1 Active com os padrões do código (`RegistryDefaults`), autor `system:registry-defaults`, sem aprovador. Item existente não é recarregado, mesmo que o padrão do código mude.

Decidido na API e nos eventos do Registry (T-12):

- **Rotas.** `/registry/items` lista os itens com o número da Active; o item é endereçado por tipo e chave (`/registry/items/{kind}/{key}/versions`, `/active`, `/audit`), e a versão pelo id (`/registry/versions/{id}`, `/submit`, `/approve`, `/reject`). Propor é `POST` em `/registry/items/{kind}/{key}/versions`. Autor e revisor vêm do token. Erros saem em `ProblemDetails` com o código estável em `code`: entrada inválida 400, versão inexistente 404, quatro olhos 403, transição fora de hora 409.
- **Um evento por ativação, na mesma transação.** Toda versão que vira Active (na aprovação, pelo job de vigência ou na carga inicial) grava o evento na `admin_outbox` junto com a mudança. Perfil de fonte emite `source.registered`; `FieldPolicySet`, `CurationSla` e `RetentionPolicy` emitem `policy.changed`. O payload traz a configuração completa e o número da versão, para o consumidor não precisar chamar a API. Rejeição não emite nada.
- **Chave no `im.admin.v1`.** `SourceId` para perfil de fonte e o caminho `<Kind>/<Key>` para política (por exemplo, `FieldPolicySet/default`). Com o tópico compactado, ele guarda a versão vigente de cada item, inclusive a da carga inicial.
- **EventId** é o UUID v5 do id da versão: cada versão ativa uma vez só, então o id não se repete.
- **Outbox própria** na tabela `admin_outbox` (mesma forma da `outbox` do Master, com prefixo porque no compose os hosts usam o mesmo banco). Com `Admin:Kafka:Enabled` falso, os eventos vão para o log.

Decidido no conflito de identidade (T-20):

- **Outbox própria do Normalizer** na tabela `normalizer_outbox`, criada com o schema de identidade. Mesma forma da `outbox` do Master. Não reutiliza a tabela do Master: a migração dele cria `outbox` sem `IF NOT EXISTS`, então o segundo host que a criasse quebraria a subida. O conflito de identidade entra nessa outbox na mesma transação da quarentena, e o Normalizer drena para o `im.dq.v1` quando o candidate vai pelo Kafka. Sem Kafka, o dreno vai para o log. O formato do evento está em `09-eventos.md`.
- **Job de vigência.** A cada 30 segundos, ativa as versões Approved cujo `effective_from` já passou, em ordem de vigência. A ativação trava a versão, então duas instâncias não ativam a mesma versão duas vezes.

### Cliente do Registry (Fase 1)

Decidido na implementação do `InstrumentManager.Registry.Client` (T-13):

- **Carga na subida, antes do host seguir.** Cada item é lido em cascata: Registry (`/registry/items/{kind}/{key}/active`, com timeout de 5 segundos por chamada) → última versão carregada → padrão do código. Conteúdo que o Domain recusa conta como indisponível e passa ao degrau seguinte.
- **Última carregada em disco local.** Toda versão vinda do Registry, pela API ou por evento, é gravada num JSON por item (`<Kind>.<Key>.json`) no diretório configurado do host, por escrita em arquivo temporário e troca. Falha de disco é aviso no log, não derruba o host.
- **Reload pelo conteúdo do evento.** O `source.registered` e o `policy.changed` já trazem a configuração completa e o número da versão; o cliente aplica o conteúdo sem chamar a API. Versão menor que a em uso é ignorada (e a mesma versão só troca a origem de cópia local para Registry), o que também deduplica reentregas. Evento com conteúdo inválido falha no handler e vai para a DLQ; o valor em uso fica.
- **Um grupo de consumo por instância.** Cada instância consome o `im.admin.v1` com um grupo próprio (`<prefixo>.<uuid>`), criado a cada subida: todas recebem todas as mudanças, e o grupo novo lê o tópico compactado desde o início, descartando pela versão o que já está em uso.
- **Retentativa enquanto no fallback.** Item na cópia local ou no padrão do código volta a consultar o Registry a cada minuto (configurável), para não depender da próxima mudança publicada.
- **Métrica da origem.** `im.registry.config_origin` (valor 1, atributos `kind`, `key` e `origin`), base do alerta de padrão do código em uso.

Decidido na ligação dos hosts (T-14):

- **Seção por módulo.** Na `api`, a leitura é no próprio processo, sem HTTP. No `worker`, `Shared:Registry` vale para todos. Com o módulo sozinho: `Master:Registry`, `Normalizer:Registry` e `Landing:Registry`, com `BaseAddress`, `LocalCopyDirectory` e, opcionais, `RequestTimeout`, `RetryInterval` e `ConsumerGroupPrefix` (`RegistryClientOptions.From`).
- **Registry desligado sem `BaseAddress`.** O host registra cada item fixo no padrão do código (`AddRegistryCodeDefault`, origem `CodeDefault`), sem chamada HTTP, retentativa nem consumidor: é o modo da Fase 0 e dos testes. Endereço configurado e Admin.Api fora do ar é outro caso: cascata e retentativa normais.
- **Reload só com Kafka no host.** O Master consome o `im.admin.v1` quando já usa o Kafka (`Master:Kafka:Enabled` ou candidate pelo Kafka), e o Normalizer quando o candidate vai pelo Kafka. Sem Kafka, o host fica com a versão da subida.
- **O que cada host lê.** Master: `FieldPolicySet` (lido uma vez por candidate, para não misturar versões no meio da aplicação) e `RetentionPolicy` (lido a cada limpeza da `candidate_inbox` e da `outbox` publicada). Landing: `RetentionPolicy` (lido a cada limpeza dos lotes). Normalizer: os perfis de todas as fontes e os tipos de enriquecimento; o padrão da Nelogica depende do ambiente (Shadow em `Local` e dev, Off nos demais). Quality: `CurationSla` e os perfis de todas as fontes (SLA de frescor), pela seção `Quality:Registry`. A `SeededFieldPolicy` e a chave `Master:CandidateInbox:RetentionDays` deixaram de existir.
- **`reproject` numa carga só.** O comando faz a mesma cascata uma vez, sem retentativa nem reload, e imprime a origem e a versão da política usada.

Decidido na coleção de perfis (Fase 2.1, T-03):

- **Todos os perfis, sem lista no código.** `IRegistryCollection<SourceProfile>` traz os perfis de todas as fontes, buscados pelo `SourceId`. Na subida, o host lista os itens (`GET /registry/items`) e carrega cada um com a cascata acima. Com o Admin.Api fora do ar, valem as cópias locais do diretório e os padrões do código, e a retentativa também completa a lista.
- **Fonte nova sem reiniciar.** O `source.registered` de uma chave desconhecida cria o item na coleção. Isso depende do Kafka no host, como todo reload.
- **Fonte sem perfil.** O lote falha antes do primeiro item e segue a retentativa e a quarentena do Normalizer. Aprovado o perfil, `retry --batch` libera o lote que já foi para a quarentena.
- **`reproject` pelo perfil da fonte do lote.** Vale para `--batch`, `--instrument` e `--source`: claim fora dos alvos Active e Shadow não é aplicado. Claim Active de fonte que não cria instrumento também não, porque depende de aprovação (`04-survivorship.md`).

Decidido nos tipos e políticas de enriquecimento (Fase 2.1, T-06):

- **Schema validado na proposta.** O `payloadSchema` segue o JSON Schema 2020-12 e é compilado quando a versão é proposta. Palavra-chave com valor inválido, `$ref` para arquivo ou rede e outro dialeto são recusados.
- **Troca de schema.** `version` é a versão do schema que o item cita, não a do item no Registry. `previousSchema` (`version` e `payloadSchema`) mantém a anterior aceita; propor sem ele retira a versão.
- **Nome do tipo.** Letras, dígitos e hífen, começando por letra, porque o nome entra em chave de mensagem e em `include=`.
- **Sem regra.** O envio passa por aprovação (`Manual`). O encerramento é automático se for válido, como no padrão de `closeApproval`.
- **Item sem instrumento.** Só contam alvos e regras que valem para todas as classes.
- **Campo obrigatório ausente é recusado** em todo conteúdo do Registry. Antes, um alvo sem `mode` era lido como Active.

### Recálculo por mudança de política (Fase 1)

Decidido na implementação do recálculo no Master (T-15, decisão 14 do design da Fase 1):

- **Gancho no Registry.Client, não um segundo consumidor.** O host registra um `IRegistryConfigObserver<T>`, avisado quando o item passa a usar outra versão (carga da subida, retentativa ou evento), já com `Current` trocado. O Master registra um para `FieldPolicySet` que só acorda o `FieldPolicyRecalculationWorker`; o `im.admin.v1` continua com um consumidor só, o do Registry.Client. Observador que falha é erro no log e não desfaz a troca.
- **O que recalcular é puro.** `FieldPolicyDiff.Between(base, nova)` (Domain) devolve, por classe da política nova, todos os caminhos (classe nova, ordem de fontes ou `defaults` mudados) ou só os caminhos cuja política ou grupo mudou, com o grupo inteiro. Classe que saiu da política não é recalculada.
- **Retomável e um por vez.** Tabela `field_policy_recalculation` (versão, política, base, status `Running`/`Completed`/`Superseded`, último `instrument_id`). Os instrumentos das classes afetadas que têm claim num caminho afetado são lidos em lotes de 100 pela ordem do id, e o cursor é gravado a cada lote; a subida retoma de onde parou. Só um `Running` por vez.
- **A base é a última política aplicada por inteiro.** A versão nova herda a base do recálculo em andamento, que passa a `Superseded`; sem ele, a política do último `Completed`; sem nenhum, o padrão do código (com que o Master resolvia antes do Registry). Versão menor ou igual a uma já pedida é ignorada, para uma réplica atrasada não rebaixar o recálculo.
- **Só a versão em uso.** O recálculo roda com a política gravada na linha e só enquanto ela é a versão em uso no host; com o Registry desligado (padrão do código, sem versão) não há recálculo.
- **Mesma transação do candidate.** Cada instrumento é recalculado pelo `CandidateApplier` numa transação, a partir dos claims gravados, sem claim novo: só campo com resultado diferente grava `ResolvedField` e evento. Os eventos levam `causation_id` `FieldPolicySet/default@<versão>` e `correlation_id` nulo, porque o `correlation_id` da outbox é o lote do Landing que o `reproject --instrument` relê.

### Segurança e audiência (Fase 1)

Decidido na T-27 (`InstrumentManager.Auth`, usado pela Query API, pelo Admin.Api, pelo Quality e pelo Master):

- **Emissor por ambiente.** No ambiente `Local` (compose e testes), um emissor local assina os tokens (`POST /local/token` com o usuário) e o Admin.Web mostra um botão por usuário. Nos demais, JWT do Cognito (`Authentication:Authority` e `Authentication:Audience`). O access token do Cognito sem `aud` vale quando o `client_id` confere.
- **Papéis.** `reader`, `curator`, `approver` e `admin`. No Cognito, cada papel é um grupo do user pool (`cognito:groups` vira `role`).
- **Audiência de negócio.** A claim `audience` precisa vir no token, com `internal` ou `partner:<id>`. A política padrão de todas as rotas exige usuário autenticado e audiência `internal`; parceiro ainda não tem rota.
- **Políticas.** `Read` (todos os papéis internos): consulta do cadastro e da proveniência. `Curate` (curator): fila, decisão e descarte. `ReadShadow` (curator, admin, approver): relatório Shadow. `ProposeRegistry` (admin): propor e enviar versão. `ApproveRegistry` (approver): aprovar ou rejeitar. `ReadRegistry` (reader, admin, approver): leitura do Registry, inclusive pelo cliente de serviço dos hosts. `ReadEvents` (admin): diário de eventos.
- **Hosts como clientes.** Normalizer, Master e Quality leem o Registry com client credentials (`Registry:TokenEndpoint`, `ClientId` e `ClientSecret`).

### Observabilidade (Fase 1)

Decidido na T-30. Todos os hosts exportam traces e métricas por OTLP para o coletor (`ops/otel/collector.yaml`), que manda as métricas ao Prometheus e os traces ao Jaeger no compose. Um lote vira um trace só, do Landing à publicação no Kafka.

- **Painéis** em `ops/grafana/dashboards/`: Fontes (idade do último lote, fonte atrasada, descartes por escopo, origem da configuração e cobertura de campos), Curadoria (conflitos abertos e issues por etapa do SLA), Shadow (divergência e cobertura), Enriquecimento (itens por tipo, fonte e resultado, idade da fila de aprovação e das referências pendentes) e Kafka e DLQ (publicadas, consumidas, desviadas e idade da DLQ).
- **Regras de alerta** em `ops/grafana/provisioning/alerting/rules.yaml`: issue na etapa de alerta do SLA, fonte atrasada, DLQ crescendo, divergência Shadow acima do limiar, enriquecimento há mais de 1 dia na aprovação, item há mais de 3 dias esperando instrumento e host usando o padrão do código no lugar do Registry. O limiar de cada regra fica nesse arquivo, não no Registry.
- **Cliente Kafka sem broker:** `im.messaging.brokers_restored` conta, por cliente, as vezes em que o vigia da `InstrumentManager.Messaging` recuperou um consumidor ou produtor que tinha esquecido todos os brokers (defeito do librdkafka, no README da biblioteca). Ainda sem painel nem regra de alerta.
