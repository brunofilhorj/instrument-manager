# Solução e acesso

## Componentes da solução

| Projeto | Tipo | Papel |
| --- | --- | --- |
| InstrumentManager.Contracts | Biblioteca | Eventos, DTOs e schemas Avro (`Schemas/<evento>/v<n>.avsc`). É o único projeto que os consumidores referenciam. |
| InstrumentManager.Domain | Biblioteca | Modelo canônico, survivorship e bitemporalidade, sem dependência de infraestrutura. Desde a Fase 1, também os tipos do Registry e as decisões puras de escopo, Shadow, SLA e retenção. |
| InstrumentManager.Messaging | Biblioteca | Produtor e consumidor Kafka com Avro e Confluent Schema Registry, DLQ e reprocessamento (Fase 1). |
| InstrumentManager.Registry.Client | Biblioteca | Carga da configuração do Registry em cascata (API, cópia local, padrão do código) e reload pelo `im.admin.v1` (Fase 1). |
| InstrumentManager.Auth | Biblioteca | Autenticação (Cognito ou emissor local), audiência e papéis das APIs (Fase 1). |
| InstrumentManager.ApiDocs | Biblioteca | Documento OpenAPI das APIs e interfaces Scalar e Swagger UI, só em `Local` e `Development`. `ApiDocs:Interface` escolhe `Both` (padrão), `Scalar`, `Swagger` ou `None`. Anúncio, proxy e telemetria do Scalar ficam desligados. |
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
| Enrichers.Host | Worker Service | Hospeda os IFacetEnricher (Fase 3.5), que publicam na esteira. |
| RelatedProducts | Biblioteca do Enrichment | Produtos, componentes e ofertas (Fase 2.3). |
| Query.Api | ASP.NET Core | Read model, busca e include de facetas. |
| DataLake | Worker | Consolida os tópicos internos e publica em `im.datalake.*`, mais o snapshot diário em Parquet (Fase 5). |
| Distribution | Worker | Assinaturas e webhooks. Sem fase definida. |
| Admin.Api, Admin.Web | ASP.NET Core + React (TypeScript, Vite) | Registry com aprovação e diário de eventos (Admin.Api). Consulta de instrumentos, fila e decisão de curadoria, perfil e relatório Shadow das fontes, tipos e políticas de enriquecimento, aprovações e notificações (Admin.Web, que chama o Admin.Api, o Quality, a Query API e o Master). |

Transversal: OpenTelemetry e Microsoft.Extensions.Resilience (Polly). O ambiente local é o `docker-compose.yml`, com todos os hosts da Fase 1, o Enrichment e as dependências (PostgreSQL, Kafka, Schema Registry, coletor OTLP, Jaeger, Prometheus e Grafana).

## Uso interno, aberto a parceiros

Hoje só há consumidores internos, mas o desenho não fecha a porta:

1. Toda chamada carrega uma **audiência** (`internal` ou `partner:id`) e passa por políticas de autorização do ASP.NET Core desde o primeiro dia. Na Fase 1, todas as rotas exigem `internal` (ver `10-infra-e-configuracao.md`, Segurança e audiência).
2. Parceiros entram por um API gateway com OAuth2 (client credentials), escopos por faceta e por universo de instrumentos (ex.: só a carteira do parceiro).
3. A visão de parceiro é uma projeção separada: sem a faceta de produtos relacionados e sem campos internos, a menos que seja liberado.
4. Tópicos internos nunca são expostos. Parceiros usam REST, webhook ou o Streaming Gateway, que aplica a mesma política por conexão.
5. Rate limit por cliente e trilha de auditoria de acesso.

## Acesso restrito (Fase 3.6)

Hoje cada `EnrichmentType` lista as audiências que podem lê-lo, mas só existe `internal`: todo usuário interno lê tudo. A 3.6 permite restringir um tipo a parte dos usuários.

1. **Por tipo de enriquecimento.** O tipo lista os perfis de leitura que o liberam (ex.: `gerencial`, `escritorio-x`). Sem perfil na lista, todo usuário interno lê. É configuração no Registry, com aprovação.
2. **Dado sensível é um tipo próprio.** Assim o produto continua visível a todos, e só a informação sensível sobre ele é restrita. Não há restrição por campo.
3. **Quem não pode ler não sabe que existe.** Vale a regra do `include=`: a resposta sai sem o tipo.
4. **Vale no caminho todo.** Além da Query API, o conteúdo passa pela curadoria, pelo diário de eventos, pelo Landing, pelos tópicos internos e pelo Data Lake. Nenhum deles pode contornar a restrição.
5. **Escritório é usuário interno.** O login dele vem do Cognito integrado ao AD, com audiência `internal`. Parceiro (`partner:<id>`) é o sistema ou a pessoa sem vínculo com a companhia.

### Papel e perfil de leitura

São duas coisas independentes, e cada pessoa pode ter as duas:

| | Papel | Perfil de leitura |
| --- | --- | --- |
| Define | O que a pessoa pode fazer: menu e ações | Quais dados restritos ela pode ver |
| Valores | `reader`, `curator`, `approver` e `admin`, fixos no código | Criados no Admin, conforme a necessidade |
| Origem | Grupo do Cognito/AD | Grupo do Cognito/AD, ligado ao perfil no Registry |

- **Cadastro.** O `admin` propõe o perfil e o grupo correspondente, e o `approver` aprova, como nas demais configurações. Quem pertence ao grupo é definido no AD. Escritório novo é um grupo e um perfil, sem mudar código.
- **Os perfis se somam.** Quem tem dois vê os dados dos dois. Sem perfil, vê só o que não é restrito.
- **Papel não libera dado restrito**, nem o `admin`. Ele configura o acesso, mas só lê se tiver o perfil.
- **Curadoria de item restrito exige os dois:** o papel `curator` e um perfil que libere o tipo, porque o curador precisa ver o conteúdo para decidir.

A definir na spec:

- Quais são os primeiros perfis.
- Se já existe um grupo por escritório no AD e se ele chega ao token do Cognito.
- O que acontece com um item restrito quando nenhum curador tem o perfil.
- Como ligar um enriquecimento a um produto relacionado. Hoje o item só se liga a instrumento.
