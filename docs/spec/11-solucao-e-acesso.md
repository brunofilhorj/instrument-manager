# Solução e acesso

## Componentes da solução

| Projeto | Tipo | Papel |
| --- | --- | --- |
| InstrumentManager.Contracts | Biblioteca | Eventos, DTOs e schemas Avro (`Schemas/<evento>/v<n>.avsc`). É o único projeto que os consumidores referenciam. |
| InstrumentManager.Domain | Biblioteca | Modelo canônico, survivorship e bitemporalidade, sem dependência de infraestrutura. Desde a Fase 1, também os tipos do Registry e as decisões puras de escopo, Shadow, SLA e retenção. |
| InstrumentManager.Messaging | Biblioteca | Produtor e consumidor Kafka com Avro e Confluent Schema Registry, DLQ e reprocessamento (Fase 1). |
| InstrumentManager.Registry.Client | Biblioteca | Carga da configuração do Registry em cascata (API, cópia local, padrão do código) e reload pelo `im.admin.v1` (Fase 1). |
| InstrumentManager.Auth | Biblioteca | Autenticação (Cognito ou emissor local), audiência e papéis das APIs (Fase 1). |
| InstrumentManager.Persistence | Biblioteca | Executor das migrações dos hosts, com checksum no diário (Fase 2.0). |
| InstrumentManager.Telemetry | Biblioteca | OpenTelemetry comum aos hosts (Fase 1). |
| Sources, Sdk.Enrichers | Pacotes NuGet | Contratos e adaptadores de entrada; contrato de enriquecedor. |
| InstrumentManager.Streaming | Pacote NuGet opcional | Gateway SignalR para assinaturas no navegador. |
| Connectors.Host | Worker Service | Hospeda os adaptadores configurados no Registry. |
| Landing | Worker + object storage | Payload bruto imutável. |
| Normalizer | Worker | Mapeadores e crosswalk de identificadores. |
| Master | Worker + API + PostgreSQL | Claims, campos resolvidos e outbox. A API só tem a leitura da proveniência. |
| Quality | Worker + API | Regras, conflitos e curadoria. |
| CorporateActions | Worker + PostgreSQL | Eventos corporativos e calendários. |
| Enrichment | Worker + PostgreSQL | Esteira de enriquecimento: validação, política de aprovação e aplicação (Fase 2.1). |
| Pricing | Biblioteca do Enrichment | Observações e preço vigente (Fase 2.2). Vira host se o volume pedir. |
| Enrichers.Host | Worker Service | Hospeda os IFacetEnricher (Fase 3), que publicam na esteira. |
| RelatedProducts | Biblioteca do Enrichment | Produtos, componentes e ofertas (Fase 2.3). |
| Query.Api | ASP.NET Core | Read model, busca e include de facetas. |
| Distribution | Worker | Assinaturas, snapshots e webhooks. |
| Admin.Api, Admin.Web | ASP.NET Core + React (TypeScript, Vite) | Registry com aprovação e diário de eventos (Admin.Api). Consulta de instrumentos, fila e decisão de curadoria, perfil e relatório Shadow das fontes, tipos e políticas de enriquecimento, aprovações e notificações (Admin.Web, que chama o Admin.Api, o Quality, a Query API e o Master). |

Transversal: OpenTelemetry e Microsoft.Extensions.Resilience (Polly). O ambiente local é o `docker-compose.yml`, com todos os hosts da Fase 1, o Enrichment e as dependências (PostgreSQL, Kafka, Schema Registry, coletor OTLP, Jaeger, Prometheus e Grafana).

## Uso interno, aberto a parceiros

Hoje só há consumidores internos, mas o desenho não fecha a porta:

1. Toda chamada carrega uma **audiência** (`internal` ou `partner:id`) e passa por políticas de autorização do ASP.NET Core desde o primeiro dia. Na Fase 1, todas as rotas exigem `internal` (ver `10-infra-e-configuracao.md`, Segurança e audiência).
2. Parceiros entram por um API gateway com OAuth2 (client credentials), escopos por faceta e por universo de instrumentos (ex.: só a carteira do escritório).
3. A visão de parceiro é uma projeção separada: sem a faceta de produtos relacionados e sem campos internos, a menos que seja liberado.
4. Tópicos internos nunca são expostos. Parceiros usam REST, webhook ou o Streaming Gateway, que aplica a mesma política por conexão.
5. Rate limit por cliente e trilha de auditoria de acesso.
