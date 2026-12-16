# Serviços

## Camadas e serviços

### Ingestão

#### Source Connectors

Entrada agnóstica de transporte: um único contrato (iniciar, parar, saúde) é implementado por adaptadores de Kafka, RabbitMQ, SQS, REST (polling ou webhook), arquivos (SFTP/S3/local) e banco (polling ou CDC). Cuida de autenticação, agendamento e rate limit. Nenhuma regra de negócio. Nova fonte é um novo plugin.

- **Dados próprios:** Configuração de fontes, checkpoints de leitura
- **Publica:** `raw.received`
- **Consome:** `Agendamentos e comandos de backfill`
- **Tecnologia sugerida:** Workers .NET 10 com SDK de plugin (pacote NuGet)
- **Risco:** Detalhe do fornecedor vazando para o núcleo. Mantenha a camada anticorrupção estrita.

#### Raw Landing

Guarda cada lote bruto com hash, fonte e horário. Permite auditoria, replay e reprocessamento quando um mapeamento mudar, sem reconsultar o fornecedor.

- **Dados próprios:** Objetos brutos, índice de lotes
- **Publica:** `raw.stored`
- **Consome:** `raw.received`
- **Tecnologia sugerida:** Object storage (S3/GCS) + Parquet
- **Risco:** Custo de armazenamento. Defina retenção por fonte.

#### Normalization & Mapping

Converte o schema de cada fonte para o modelo canônico com mapeamentos versionados (configuração, não código). Resolve identidade: ISIN, ticker B3, FIGI, código do fornecedor e ID interno ficam em um crosswalk.

- **Dados próprios:** Mapeamentos, crosswalk de identificadores
- **Publica:** `instrument.candidate`
- **Consome:** `raw.stored`
- **Tecnologia sugerida:** Regras declarativas (JSON/YAML) + motor de transformação
- **Risco:** Match ambíguo cria duplicata. Use score de confiança e mande os casos duvidosos para curadoria.

### Núcleo

#### Instrument Master

Fonte da verdade do instrumento: ID interno imutável, tipo, emissor, termos contratuais, ciclo de vida e hierarquia (opção → subjacente). Aplica survivorship por campo (prioridade de fonte, frescor, confiança) e guarda proveniência e histórico bitemporal.

- **Dados próprios:** Instrumentos, versões, proveniência por campo
- **Publica:** `instrument.created, instrument.updated, instrument.status-changed`
- **Consome:** `instrument.candidate, dq.resolved, corporate-action.applied`
- **Tecnologia sugerida:** PostgreSQL com JSONB para extensões por classe de ativo (renda fixa, renda variável, fundos); outbox → Kafka
- **Risco:** Modelo canônico que incha. Mantenha o núcleo pequeno e use extensões por classe de ativo.

#### Data Quality & Stewardship

Regras de validação, detecção de conflito entre fontes, SLA de frescor, fila de revisão manual e overrides auditados.

- **Dados próprios:** Regras, issues, decisões de curadoria
- **Publica:** `dq.conflict-detected, dq.resolved`
- **Consome:** `instrument.candidate`
- **Tecnologia sugerida:** Motor de regras + UI de curadoria
- **Risco:** Virar gargalo humano. Automatize resolução de baixo risco.

#### Corporate Actions & Calendars

Dividendos, splits, bonificações, vencimentos, séries de opções e calendário de pregão. Aplica ajustes e dispara atualização do instrumento.

- **Dados próprios:** Eventos corporativos, calendários
- **Publica:** `corporate-action.applied`
- **Consome:** `instrument.updated`
- **Tecnologia sugerida:** PostgreSQL
- **Risco:** Ajuste retroativo de histórico. Depende do modelo bitemporal do master.

### Facetas

#### Pricing & Market Data

Guarda observações de preço de várias fontes (Nelogica para mercado, Pricing externo para preço de modelo), valida cada uma, escolhe o preço vigente por política e detecta divergência entre fontes. Atraso aceito, sem tick a tick. Escrita append-only; separado do master para escalar de forma independente. O cálculo de curva fica no Pricing externo.

- **Dados próprios:** Séries temporais de preço
- **Publica:** `price.updated (com throttle), price.eod`
- **Consome:** `instrument.created`
- **Tecnologia sugerida:** Aurora PostgreSQL com partições por tempo; ElastiCache para último preço
- **Risco:** Misturar cotação com atraso e fechamento sem rótulo. Exponha o horário e a defasagem de cada preço.

#### Market Analysis Enrichers

Enriquecedores plugáveis: liquidez, volatilidade, rating, classificação setorial, tags e sinais. Cada um publica uma faceta versionada e declara suas dependências.

- **Dados próprios:** Facetas de análise
- **Publica:** `facet.analytics.updated`
- **Consome:** `instrument.updated, price.eod`
- **Tecnologia sugerida:** Jobs e streams independentes com contrato de faceta
- **Risco:** Dependência circular entre enriquecedores. Use um DAG explícito.

#### Related Products Linker

Mantém o vínculo entre o instrumento e os produtos ligados a ele: operações estruturadas da corretora, empréstimo de ativos (BTC), termo e outros tipos registrados no Registry. Guarda referência, tipo, papel (perna, subjacente, hedge), estado e um resumo de atributos, nunca o produto inteiro. Quem consulta o ativo com `include=relatedProducts` vê o que está ativo e segue o link. Substitui o Strategy Linker: estratégia virou um tipo de produto (Fase 2).

- **Dados próprios:** Produtos relacionados e suas pernas
- **Publica:** `facet.related-products.updated`
- **Consome:** `RelatedProductEvent` e `RelatedProductSnapshot` (contrato de entrada genérico), por qualquer transporte via o mesmo contrato de fonte
- **Tecnologia sugerida:** Fonte plugável (mesmo contrato dos Connectors) + PostgreSQL; reconciliação por snapshot do sistema de origem
- **Risco:** Acoplamento reverso. O Instrument Manager escuta os sistemas de origem e nunca os chama.

### Consumo

#### Instrument Query API

Compõe master + facetas em uma visão única. Exemplo: GET /instruments/{id}?include=pricing,analytics,strategies. Busca por qualquer identificador, filtros e texto. Modelo materializado e cache.

- **Dados próprios:** Read model, índice de busca
- **Publica:** `—`
- **Consome:** `instrument.*, facet.*`
- **Tecnologia sugerida:** ASP.NET Core (REST/gRPC), OpenSearch, Redis
- **Risco:** Consistência eventual. Exponha versão e asOf na resposta.
- **Formato de `fields`:** JSON aninhado por segmento do caminho canônico é o padrão (`application/json`). O formato por caminho (`{"fixedIncome.indexer": "CDI"}`) sai com `Accept: application/vnd.instrument-manager.flat+json`. Outro `Accept` devolve `406`, e a resposta traz `Vary: Accept`. `heldFields` usa os caminhos nos dois formatos. Decidido na Fase 0, antes de existir consumidor: o padrão é o JSON que qualquer cliente espera, e o formato por caminho fica para quem cruza campo com `heldFields` e eventos. Consequência: o modelo canônico não pode ter caminho que seja valor e prefixo de outro (`a` e `a.b`).

#### Distribution & Subscriptions

Entrega mudanças por tópicos Kafka com schema registry, snapshots completos, webhooks e arquivos. Contratos versionados e compatíveis. Inclui o Streaming Gateway opcional: um pacote .NET (SignalR/WebSocket) que expõe as assinaturas a navegadores, já que o browser não fala o protocolo do Kafka.

- **Dados próprios:** Assinaturas, schemas
- **Publica:** `tópicos públicos por faceta`
- **Consome:** `instrument.*, facet.*`
- **Tecnologia sugerida:** Kafka + Schema Registry (Avro/Protobuf); Streaming Gateway em ASP.NET Core + SignalR (cliente @microsoft/signalr)
- **Risco:** Breaking change nos contratos. Compatibilidade backward obrigatória. No gateway, aplique conflation e limite por conexão.

### Controle

#### Source Registry & Admin

Cadastro de fontes, prioridade por campo, mapeamentos, saúde e custo por fonte. Onboarding de uma nova fonte sem deploy do núcleo.

- **Dados próprios:** Registro de fontes, políticas de survivorship
- **Publica:** `source.registered, policy.changed`
- **Consome:** `métricas de saúde`
- **Tecnologia sugerida:** ASP.NET Core + UI em React
- **Risco:** Configuração sem revisão. Exija auditoria e aprovação para mudar prioridades.
