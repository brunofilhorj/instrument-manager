# Solução e acesso

## Componentes da solução

| Projeto | Tipo | Papel |
| --- | --- | --- |
| InstrumentManager.Contracts | Biblioteca | Eventos (Protobuf/Avro), DTOs e schemas. É o único projeto que os consumidores referenciam. |
| InstrumentManager.Domain | Biblioteca | Modelo canônico, survivorship e bitemporalidade, sem dependência de infraestrutura. |
| Sources, Sdk.Enrichers | Pacotes NuGet | Contratos e adaptadores de entrada; contrato de enriquecedor. |
| InstrumentManager.Streaming | Pacote NuGet opcional | Gateway SignalR para assinaturas no navegador. |
| Connectors.Host | Worker Service | Hospeda os adaptadores configurados no Registry. |
| Landing | Worker + object storage | Payload bruto imutável. |
| Normalizer | Worker | Mapeadores e crosswalk de identificadores. |
| Master | Worker + PostgreSQL | Claims, campos resolvidos e outbox. |
| Quality | Worker + API | Regras, conflitos e curadoria. |
| CorporateActions | Worker + PostgreSQL | Eventos corporativos e calendários. |
| Pricing | Worker + API + TimescaleDB | Preços com atraso; Redis para o último valor. |
| Enrichers.Host | Worker Service | Hospeda os IFacetEnricher. |
| RelatedProducts | Worker + PostgreSQL | Produtos relacionados (operações estruturadas, BTC, termo) e vínculos. Substitui o StrategyLinker. |
| Query.Api | ASP.NET Core | Read model, busca e include de facetas. |
| Distribution | Worker | Assinaturas, snapshots e webhooks. |
| Admin.Api, Admin.Web | ASP.NET Core + React (TypeScript) | Registry, curadoria e saúde das fontes. |

Transversal: OpenTelemetry, Microsoft.Extensions.Resilience (Polly) e .NET Aspire para o ambiente local.

## Uso interno, aberto a parceiros

Hoje só há consumidores internos, mas o desenho não fecha a porta:

1. Toda chamada carrega uma **audiência** (`internal` ou `partner:id`) e passa por políticas de autorização do ASP.NET Core desde o primeiro dia.
2. Parceiros entram por um API gateway com OAuth2 (client credentials), escopos por faceta e por universo de instrumentos (ex.: só a carteira do escritório).
3. A visão de parceiro é uma projeção separada: sem a faceta de produtos relacionados e sem campos internos, a menos que seja liberado.
4. Tópicos internos nunca são expostos. Parceiros usam REST, webhook ou o Streaming Gateway, que aplica a mesma política por conexão.
5. Rate limit por cliente e trilha de auditoria de acesso.
