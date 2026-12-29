# Serviços

Cada serviço abaixo é um módulo, com código e tabelas próprios. Os que já existem são implantados em três aplicações: `worker` (Landing, Normalizer, Master e Enrichment), `api` (Query API, Admin.Api, Quality e a proveniência do Master) e `web` (Admin.Web). Ver `11-solucao-e-acesso.md`.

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
- **Proveniência por HTTP:** `GET /instruments/{id}/provenance` explica um instrumento para a Admin.Web: papel e linhas irmãs, identificadores com vigência, histórico dos campos e claims. É leitura de auditoria, uma por vez. Quem consome o cadastro continua na Query API. Vêm os 20 claims mais recentes por campo e os que venceram; claim Shadow só para quem lê o relatório Shadow.
- **Risco:** Modelo canônico que incha. Mantenha o núcleo pequeno e use extensões por classe de ativo.

#### Data Quality & Stewardship

Regras de validação, detecção de conflito entre fontes, SLA de frescor, fila de revisão manual e overrides auditados.

- **Dados próprios:** Regras, issues, decisões de curadoria
- **Responsável pela issue:** só ele decide ou descarta, e a API recusa os demais. Qualquer curador pode assumir a issue de outro, e a troca fica no histórico. Na aprovação em lote, o item sem responsável é assumido por quem decide, e o que está com outra pessoa é recusado.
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

#### Enrichment

Host da esteira de enriquecimento (Fase 2.1): valida cada item pelo tipo, aplica a política de aprovação e grava o resultado. Não conhece produtor. Carrega Pricing e Related Products como bibliotecas.

- **Dados próprios:** Itens, decisões e leitura por tipo
- **Publica:** `enrichment.applied, enrichment.rejected`, `instrument.candidate` (destino Claims), `dq.conflict-detected`
- **Consome:** `enrichment.received, dq.resolved`
- **Tecnologia sugerida:** Worker .NET + PostgreSQL
- **Risco:** Regra de um tipo vazar para a esteira. Regra própria fica no handler.

#### Pricing & Market Data

Guarda observações de preço de qualquer fonte, valida cada uma e escolhe o preço vigente por política. Atraso aceito, sem tick a tick. Separado do master. O cálculo de curva fica no Pricing externo. Na Fase 2.2 é uma biblioteca do módulo Enrichment.

- **Dados próprios:** Séries temporais de preço
- **Publica:** `price.updated`
- **Consome:** itens `pricing` da esteira
- **Tecnologia sugerida:** Aurora PostgreSQL com partições por tempo
- **Risco:** Misturar cotação com atraso e fechamento sem rótulo. Exponha o horário e a defasagem de cada preço.

#### Market Analysis Enrichers

Enriquecedores plugáveis: liquidez, volatilidade, rating, classificação setorial, tags e sinais. Cada um publica uma faceta versionada e declara suas dependências.

- **Dados próprios:** Facetas de análise
- **Publica:** `facet.analytics.updated`
- **Consome:** `instrument.updated, price.updated`
- **Tecnologia sugerida:** Jobs e streams independentes com contrato de faceta
- **Risco:** Dependência circular entre enriquecedores. Use um DAG explícito.

#### Related Products

Mantém as operações ligadas aos instrumentos (BTC, COE, opções flexíveis, termo) e as ofertas da corretora, em quatro entidades: definição, produto, componente e oferta (ver `02-modelo.md`). Guarda uma cópia do que o sistema de origem publica, sem dado de cliente. Na Fase 2.3 é uma biblioteca do módulo Enrichment.

- **Dados próprios:** Produtos, componentes e ofertas, com histórico
- **Publica:** `related-product.changed, product-offering.changed`
- **Consome:** itens `relatedProducts` e `productOfferings` da esteira
- **Tecnologia sugerida:** PostgreSQL
- **Risco:** Acoplamento reverso. O Instrument Manager escuta os sistemas de origem e nunca os chama.

### Consumo

#### Instrument Query API

Compõe master + facetas em uma visão única. Exemplo: GET /instruments/{id}?include=pricing,relatedProducts. Busca por qualquer identificador, filtros e texto. Modelo materializado e cache.

- **Dados próprios:** Read model, índice de busca
- **Publica:** `—`
- **Consome:** `instrument.*, facet.*`
- **Tecnologia sugerida:** ASP.NET Core (REST/gRPC), OpenSearch, Redis
- **Risco:** Consistência eventual. Exponha versão e asOf na resposta.
- **Formato de `fields`:** JSON aninhado por segmento do caminho canônico é o padrão (`application/json`). O formato por caminho (`{"fixedIncome.indexer": "CDI"}`) sai com `Accept: application/vnd.instrument-manager.flat+json`. Outro `Accept` devolve `406`, e a resposta traz `Vary: Accept`. `heldFields` usa os caminhos nos dois formatos. Decidido na Fase 0, antes de existir consumidor: o padrão é o JSON que qualquer cliente espera, e o formato por caminho fica para quem cruza campo com `heldFields` e eventos. Consequência: o modelo canônico não pode ter caminho que seja valor e prefixo de outro (`a` e `a.b`).
- **Listagem resumida:** `GET /instruments` encontra, `GET /instruments/{id}` detalha. Cada item traz `instrumentId`, `kind`, `status`, `version`, `aliases`, `issuerCnpj`, `issuerName`, `indexer`, `maturityDate` e `href` (o link do completo). Só há a visão vigente, sem `asOf` nem `include`.
  - Cada item traz também `name`. `q` busca um trecho do nome, do emissor ou de um identificador vigente, ou o `instrument_id` inteiro, e combina com os filtros. Não usa índice: percorre as linhas que os outros filtros deixam. Se o volume pesar, o caminho é `pg_trgm` ou o OpenSearch.
  - Filtros, combinados com E: `kind`, `status`, `issuerCnpj`, `indexer`, `maturityFrom` e `maturityTo` (inclusivos). Sem `status`, instrumento Pending fica fora; `status=Pending` o traz.
  - Paginação por cursor na ordem do `instrument_id`: `limit` de 1 a 100, padrão 10, e `nextCursor` nulo na última página. O valor recebido volta no parâmetro `cursor`.
  - Parâmetro desconhecido devolve `400`, para que um nome errado não passe por lista sem filtro ou página repetida.
  - O emissor de fundo listado é o próprio fundo, então `issuerCnpj` e `issuerName` saem de `fund.*` nesse caso (ver `07-fonte-inoa.md`).
  - `version` indica se o instrumento publicado mudou. Não cobre `heldFields` nem o conteúdo de `include=`.
  - `include=*`, no registro completo, traz todos os tipos de enriquecimento que a audiência pode ler, sem o cliente conhecer os nomes.
  - Carga completa não usa a listagem: lê o tópico `im.instrument.state.v1`.

#### Data Lake

Host da Fase 5. Lê os tópicos internos, consolida e publica para o Data Lake do negócio, separado por escopo (ver `09-eventos.md`, Tópicos do Data Lake). Grava também o snapshot diário em Parquet no S3.

- **Dados próprios:** Resumo do instrumento, para compor as mensagens
- **Publica:** `im.datalake.*`
- **Consome:** estado do instrumento, preço, produtos e enriquecimentos
- **Tecnologia sugerida:** Worker, Kafka + Avro, Parquet no S3
- **Risco:** Dado restrito em tópico aberto. O escopo sai da configuração do tipo e precisa de teste.

#### Distribution & Subscriptions

Sem fase definida. Entrega mudanças a outros consumidores por tópicos Kafka com schema registry, webhooks e arquivos. Contratos versionados e compatíveis. Inclui o Streaming Gateway opcional: um pacote .NET (SignalR/WebSocket) que expõe as assinaturas a navegadores, já que o browser não fala o protocolo do Kafka.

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
