# Fase 1 — Confiança e distribuição

## Visão geral

- **O quê:** tornar o cadastro da Fase 0 confiável e distribuível. Registry com escopo por fonte (alvos e modo Active, Shadow ou Off), políticas versionadas com aprovação, curadoria de conflitos com SLA, retenção configurável, eventos no Kafka com Avro e Confluent Schema Registry, e tópico de estado compactado para qualquer consumidor montar o cadastro.
- **Por quê:** a Fase 0 provou o pipeline com escopo e política fixos no código e conflitos parados na outbox. Antes de entrar preço, derivativos e fontes externas (Fase 2), a configuração precisa ser auditável, os conflitos precisam de dono e os consumidores precisam de um contrato estável.
- **Fonte:** Inoa continua a única fonte de cadastro em Active. A Nelogica entra como fonte de cadastro em Shadow no ambiente local e em dev, para exercitar a validação com uma fonte pobre em campos; em stag e prod fica Off.
- **Classes:** as mesmas da Fase 0 (ações, units, BDRs, FIIs, ETFs e CDB). Nenhuma classe nova.
- **Fora do escopo:** preço e Nelogica em Active, derivativos, eventos corporativos, facetas (Strategy Linker, prateleira, analytics), Connectors.Host e `raw.*` no Kafka, OpenSearch, integração com o Data Lake (snapshot em S3 e contrato com o time do Lake, movidos para a Fase 4), Streaming Gateway, parceiros externos em produção (a audiência existe, o gateway não), tabelas de tradução editáveis e simulação de política na UI.

## Decisões de partida

Tomadas com o usuário ao abrir a fase. O desenho detalhado está em `design.md`.

1. **Kafka entra na Fase 1.** A outbox publica de verdade, o `instrument.candidate` passa a ter adaptador Kafka (a `candidate_inbox` continua como opção) e o compose ganha Kafka local. Na AWS, MSK.
2. **Contratos em Avro** no Confluent Schema Registry, com compatibilidade backward verificada em teste.
3. **Admin.Api completa e Admin.Web mínima:** fila de curadoria, decisão e override, perfil da fonte (modo por alvo) e aprovação de política.
4. **Data Lake na Fase 4.** O desenho (tópicos `events` e `state` mais snapshot diário em Parquet no S3) está decidido, mas a integração fica para depois das fases 2 e 3. A Fase 1 entrega os tópicos com schema, que já servem ao Lake quando ele entrar.
5. **Identidade:** Amazon Cognito em dev, stag e prod; emissor local de tokens só para testes locais.
6. **Nelogica em Shadow** como fonte de cadastro de desenvolvimento, com fixtures sintéticos a partir do schema de `samples/nelogica/`.
7. **Alertas sem chat:** notificações na Admin.Web e painéis e alertas no Grafana.

## Requisitos

### 1. Kafka e contratos

1.1. O worker da outbox publica no Kafka (`KafkaOutboxPublisher` real), com chave de partição `InstrumentId` e entrega ao menos uma vez. O log continua como publicador de teste.

1.2. Os eventos públicos têm schema Avro registrado: `instrument.created`, `instrument.updated`, `instrument.status-changed`, `instrument.state`, `dq.conflict-detected`, `dq.resolved`, `source.registered`, `policy.changed`. `instrument.candidate` também, por ser tópico entre serviços.

1.3. Valor de campo (`JsonElement` nos records) vai no Avro como string com o JSON do valor. O contrato em C# não muda.

1.4. Um teste falha quando um schema novo não é compatível para trás com a versão anterior versionada no repositório.

1.5. Normalizer e Master trocam `instrument.candidate` pelo tópico `im.instrument.candidate.v1` quando configurados para Kafka. A `candidate_inbox` continua funcionando como transporte alternativo.

1.6. Consumidor Kafka com falha repetida envia a mensagem para um tópico de dead-letter (`<tópico>.dlq`) com o motivo, e há comando para reprocessar a DLQ.

1.7. **Critérios de aceite:**
- Sample do CDB no inbox → `instrument.created` e `instrument.state` lidos do Kafka local, desserializados pelo schema registrado.
- Schema com campo obrigatório novo, sem default, quebra o teste de compatibilidade.
- Mensagem envenenada no tópico do candidate vai para a DLQ sem travar as seguintes.

### 2. Tópico de estado

2.1. A cada versão publicada, o Master emite `instrument.state` no `im.instrument.state.v1` (compactado por `InstrumentId`) com o registro consolidado completo, `version`, aliases e marcadores de Pending e Held.

2.2. Um comando do Master republica o estado atual de todos os instrumentos (bootstrap de consumidor novo ou de tópico recriado) sem gerar versão nova.

2.3. **Critérios de aceite:**
- Consumidor que lê o `state` do início reconstrói o mesmo conjunto que a Query API devolve; instrumento Pending não aparece.
- `publish-state` num tópico vazio reconstrói o estado completo sem mudar a `version` de nenhum instrumento.

### 3. Registry

3.1. O Registry guarda, versionados: perfis de fonte (alvos e modo), políticas de campo (`FieldPolicy` por classe e caminho), SLA de curadoria e retenções. A semente da Fase 0 (`field-policy.v1.json`) vira a versão inicial e o padrão seguro no código.

3.2. Toda mudança tem autor, motivo e data. Mudança de política de campo e de modo de fonte exige aprovação por outra pessoa (quatro olhos). Vigência futura é opcional.

3.3. Ao ativar uma versão, o Admin.Api emite `policy.changed` ou `source.registered` no `im.admin.v1`.

3.4. Os hosts carregam a configuração ativa no início e recarregam ao receber o evento. Se o Registry estiver indisponível, usam a última versão carregada ou, na falta dela, o padrão do código.

3.5. Mudança de política de survivorship dispara recálculo em lote sobre os claims gravados. Só os campos cujo resultado mudou emitem evento (caso de teste 13 do `04-survivorship.md`).

3.6. **Critérios de aceite:**
- Rebaixar a prioridade de uma fonte, aprovar e ativar recalcula os instrumentos afetados e emite `instrument.updated` só onde o vencedor mudou.
- Quem propôs uma mudança não consegue aprová-la.
- Com o Admin.Api fora do ar, Normalizer e Master sobem com o padrão do código.

### 4. Escopo por fonte

4.1. O perfil da fonte define alvos (classes de ativo e prefixos de caminho) e o modo por alvo: Active, Shadow ou Off.

4.2. O Normalizer aplica o perfil: alvo Off é descartado com motivo e métrica; o bruto fica no Landing. A guarda fixa `InScope` do `InoaMapper` sai do mapper e vira o perfil padrão do Inoa, com o mesmo efeito da Fase 0.

4.3. Claim de alvo Shadow chega ao Master marcado como Shadow: é gravado, entra numa comparação com o resultado Active e gera divergência registrada, evento `dq.shadow-divergence-detected` e métrica, mas não altera `ResolvedField`, read model nem os eventos do instrumento. Campo que a fonte Shadow não traz conta como falta de cobertura, não como divergência.

4.4. A Nelogica é a fonte Shadow de cadastro em desenvolvimento: `NelogicaMapper` puro conforme o `06-fonte-nelogica.md`, diretório de entrada próprio, `CanCreateInstruments = false` (sem match, referência pendente) e perfil Shadow nas classes da fase no ambiente local e em dev, Off em stag e prod.

4.5. Ligar um alvo antes desligado permite reprocessar o histórico do Landing daquela fonte (o `reproject` ganha filtro por fonte).

4.6. **Critérios de aceite:**
- Perfil padrão do Inoa reproduz a Fase 0: `funds.json` ignorado com motivo, demais samples consolidados.
- Fixture da Nelogica para o ENBR3F com nome e lote diferentes do Inoa e sem CNPJ: duas divergências no relatório Shadow, CNPJ como falta de cobertura, consulta e eventos do instrumento inalterados.
- Fixture da Nelogica para um ticker que não existe no cadastro: referência pendente, nenhum instrumento criado.
- Passar a fonte de Shadow para Active (com aprovação) faz os claims dela concorrerem na survivorship a partir da ativação.

### 5. Qualidade e curadoria

5.1. O serviço Quality mantém as issues de curadoria: conflito de campo (`dq.conflict-detected` do Master), conflito de identidade (quarentena do Normalizer) e fonte atrasada (SLA de frescor).

5.2. Issue tem ciclo Open → Assigned → Resolved ou Dismissed, com histórico de quem fez o quê. Só o responsável decide ou descarta; na aprovação em lote, o item sem responsável é assumido por quem decide.

5.3. O SLA vem do Registry, por criticidade e classe, com etapas de escalonamento (aviso, responsável, alerta). Cada etapa gera notificação para os usuários ou papéis do Registry, vista na Admin.Web; a etapa de alerta e a fonte atrasada também disparam alerta no Grafana. Não há chat nem e-mail nesta fase.

5.4. O Quality mantém o relatório Shadow por fonte a partir de `dq.shadow-divergence-detected`: divergências por caminho e cobertura de campos. Divergência Shadow não abre issue.

5.5. A decisão de um conflito de campo emite `dq.resolved`. O Master aplica a decisão como claim da curadoria (`KnownSources.Curatorship`) com validade opcional. Instrumento Pending resolvido é publicado.

5.6. A decisão de um conflito de identidade (atribuir o alias a um instrumento ou descartar) emite `dq.resolved` e o Normalizer aplica em `Instrument_Aliases`. Nada é mesclado sem decisão.

5.7. Override manual expira na validade informada e o campo volta ao cálculo normal (caso de teste 10 do `04-survivorship.md`).

5.8. **Critérios de aceite:**
- CDB novo com 110% e 112% de fontes diferentes fica Pending, gera issue, a curadoria escolhe 110%, o CDB é publicado com outcome Manual.
- Issue sem ação passa pelas etapas de escalonamento conforme o SLA (com `TimeProvider` fixo), e cada etapa gera a notificação esperada.
- Fonte sem lote dentro do SLA de frescor abre issue de fonte atrasada.

### 6. Retenção

6.1. A retenção é parametrizável por fonte no Registry, com padrão no código: no Landing, lotes que mudaram o hash cadastral ficam 24 meses e os demais 30 dias; `candidate_inbox` processada fica 7 dias e `outbox` publicada pelo prazo da política.

6.2. O Landing passa a gravar no `raw_batches` se o lote mudou o hash cadastral (`InoaNormalizer.CadastralHash`) em relação ao último lote da mesma chave.

6.3. A limpeza nunca apaga lote referenciado por claim vigente nem o último lote de cada chave. O histórico bitemporal (`claim`, `resolved_field`) não tem retenção.

6.4. **Critérios de aceite:**
- Com prazos curtos em teste, lote sem mudança cadastral é apagado e lote com mudança permanece.
- `RetentionDays` da `candidate_inbox` sai do appsettings e passa a vir do Registry, com o mesmo padrão de 7 dias.

### 7. Admin.Api e Admin.Web

7.1. Admin.Api expõe o Registry: listar, propor, aprovar, rejeitar e ativar versões de perfil de fonte, política de campo, SLA e retenção, e consultar a trilha de auditoria.

7.2. A API de curadoria (no Quality) expõe a fila: listar com filtro, atribuir, decidir (escolher claim ou informar valor, com validade opcional) e descartar.

7.3. Admin.Web (React e TypeScript) tem quatro telas: fila de curadoria, detalhe e decisão da issue, perfil da fonte com modo por alvo e relatório Shadow, e aprovações pendentes. No cabeçalho, central de notificações com contador de não lidas.

7.4. **Critérios de aceite:**
- Pela Admin.Web, um curador resolve o conflito do CDB do critério 5.7 e o resultado aparece na Query API.
- Pela Admin.Web, uma mudança de modo é proposta por um usuário e aprovada por outro.

### 8. Segurança e audiência

8.1. Query API, Admin.Api e API de curadoria exigem autenticação. Toda chamada carrega a audiência (`internal` ou `partner:id`), e as políticas de autorização do ASP.NET Core são aplicadas desde já.

8.2. Papéis: `reader` (consulta), `curator` (curadoria), `approver` (aprova Registry), `admin` (propõe Registry). O provedor é o Amazon Cognito em dev, stag e prod (papéis como grupos; client credentials entre serviços). Nos testes locais e no compose, um emissor local de tokens com usuários de teste.

8.3. **Critérios de aceite:**
- Chamada sem credencial devolve `401`; curador sem papel `approver` recebe `403` ao aprovar.

### 9. Observabilidade

9.1. OpenTelemetry nos hosts com traces que levam o `BatchId` (correlation) do Landing ao Master e à publicação.

9.2. Métricas: atraso por fonte (último lote), descartes por escopo, divergências e cobertura em Shadow, conflitos abertos por criticidade, issues por etapa de SLA, tamanho e idade da DLQ, cobertura de campos por classe, origem da configuração em uso (Registry, cópia local ou padrão do código).

9.3. Painéis e regras de alerta do Grafana versionados no repositório e provisionados por arquivo: issue na etapa de alerta, fonte atrasada, DLQ crescendo, divergência Shadow acima de um limiar e hosts usando o padrão do código.

9.4. **Critérios de aceite:**
- Com o compose, um lote do CDB gera um trace ponta a ponta e as métricas aparecem no Grafana local.
- Uma issue levada à etapa de alerta (com prazo curto) dispara a regra correspondente no Grafana local.

### 10. Critérios de saída da fase

- Escopo e política mudam pelo Registry, com aprovação e auditoria, sem deploy, e o efeito aparece no cadastro e nos eventos.
- Conflito crítico tem dono, SLA e decisão aplicada; nenhum fica parado só na outbox.
- Um consumidor novo monta o cadastro completo pelo tópico de estado, com schema registrado.
- `docker compose up` sobe o ambiente da Fase 1 (Kafka, Schema Registry, Prometheus, Grafana, hosts, Admin.Web) e o roteiro do README exercita curadoria, Shadow com a Nelogica, mudança de política e alertas.
- Testes das regras novas (escopo, Shadow, recálculo, SLA, retenção, compatibilidade de schema) verdes.
