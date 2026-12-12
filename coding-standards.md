# Coding Standards

> Documento de referência para **qualquer agente de IA ou desenvolvedor** (Kiro, Claude, Gemini, Grok, Cursor, Copilot, Antigravity, etc.).
> Stack base: **.NET / C#**. Em caso de conflito com instruções pontuais do usuário, a instrução do usuário vence; em caso de dúvida, **pergunte antes de assumir**.

---

## 0. Como o agente deve usar este documento

1. Leia este arquivo inteiro antes de gerar ou alterar código.
2. **Projeto existente:** respeite a arquitetura, convenções e padrões já adotados. Não refatore estrutura sem pedido explícito.
3. **Projeto novo (do zero):** siga a seção [3. Novo projeto](#3-novo-projeto-do-zero) antes de escrever qualquer código, e proponha a arquitetura com justificativa.
4. **Escolha de tecnologia (banco, cache, mensageria):** siga a seção [5. Decisões de plataforma](#5-decisões-de-plataforma). Sempre apresente o trade-off (custo × volume × necessidade) e registre a decisão em um ADR.
5. **Dúvida sobre termo de domínio ou tradução:** pergunte. Não invente nomenclatura.
6. Prefira mudanças pequenas, coesas e testadas. Não introduza dependências sem justificar.

---

## 1. Idioma

| Item | Idioma |
|---|---|
| Identificadores (classes, métodos, variáveis, namespaces, tabelas, colunas, rotas, eventos, métricas) | **Inglês (US)** |
| Mensagens de commit, nomes de branch, PR title | **Inglês (US)** (ou conforme o projeto) |
| Comentários nos principais componentes (ver seção 1.1) | **Inglês (US)** (ou conforme o projeto) |
| Documentação funcional / ADRs / README | PT-BR (ou conforme o projeto) |
| Mensagens de log e exceções | Inglês (US) |

**Regras:**

- O padrão é **inglês (US)**. Se o projeto já adota outro idioma naquele artefato (commit em PT-BR e comentário em inglês, por exemplo), siga o que já está no projeto. Não introduza um terceiro idioma.
- Nunca misture idiomas em identificadores (`CalcularTotal`, `orderTotalValor` ❌).
- Termos de domínio sem tradução óbvia (ex.: *home broker*, *renda fixa*, *boleto*, *PIX*, *B3*, *custódia*): **pergunte** ao usuário qual termo em inglês adotar e registre em `docs/glossary.md`. Depois de definido, use sempre o mesmo.
- Termos já consagrados em inglês no mercado (`Order`, `Trade`, `Position`, `Instrument`, `Settlement`) devem ser mantidos.

### 1.1 Comentários

- Comente **o "porquê"**, não o "o quê". Código bem nomeado dispensa comentário óbvio.
- Comente obrigatoriamente os **principais componentes**: agregados, entidades e value objects de domínio, portas (interfaces), handlers de comando/consulta, adaptadores de infraestrutura, middlewares, pipelines/behaviors, jobs e consumers.
- Use **XML doc comments (`///`)** em tipos e membros públicos de componentes principais, **em inglês (US)** — ou no idioma que o projeto já usa para comentários.
- Comentários inline (`//`) apenas para regras de negócio não óbvias, workarounds e decisões de performance/segurança.
- Nunca deixe código comentado (use o controle de versão).

```csharp
/// <summary>
/// Aggregate root that represents a buy or sell order.
/// Enforces invariants for quantity, price, and valid state transitions.
/// </summary>
public sealed class Order : AggregateRoot<OrderId>
{
    // ...
}
```

---

## 2. Princípios gerais

### 2.1 Fundamentos

- **SOLID**, **DRY (com bom senso)**, **KISS**, **YAGNI**, **Separation of Concerns**, **Law of Demeter**.
- **Composição sobre herança.**
- **Domínio rico**, sem anemia: regras de negócio vivem no domínio, não em controllers, handlers ou repositórios.
- **Domínio desacoplado, sempre:** o domínio não referencia frameworks, ORM, serialização, HTTP, mensageria, cache, nem SDKs de nuvem.
- **Reaproveite código antes de criar novo.** Antes de implementar, procure no repositório e nas bibliotecas compartilhadas por abstrações existentes (ver seção 4).
- **Dependências apontam para dentro** (para o domínio). Nunca o contrário.
- **Fail fast:** valide cedo, falhe de forma explícita e previsível.
- **Imutabilidade por padrão:** `record`, `readonly`, `init`, coleções `IReadOnlyCollection<T>`.
- **Funções pequenas, com uma responsabilidade.** Se precisa de "e" para descrever, divida.

### 2.2 O que evitar

- Classes `Utils`, `Helper`, `Manager`, `Common` genéricas e sem coesão.
- Herança profunda, *God classes*, métodos com mais de ~30 linhas ou mais de 4 parâmetros.
- Primitive obsession (use Value Objects: `Money`, `Quantity`, `Ticker`, `OrderId`).
- Exceções para controle de fluxo esperado (use `Result<T>`).
- Static mutável, singletons escondidos, service locator.
- Abstração prematura: só crie interface quando houver fronteira real (porta, múltiplas implementações ou testabilidade necessária).

---

## 3. Novo projeto (do zero)

> **Regra:** antes de criar a estrutura, o agente deve levantar os requisitos abaixo (perguntando se faltarem) e **propor uma arquitetura justificada**, oferecendo alternativas quando houver dúvida razoável.

### 3.1 Perguntas de descoberta

1. Qual a complexidade do domínio? (CRUD simples, regras ricas, workflows longos, alta concorrência)
2. Quais os requisitos não funcionais? (latência, throughput, disponibilidade, consistência, auditoria, regulatório)
3. Haverá leitura e escrita com perfis muito distintos? (justifica CQRS)
4. Quantas equipes/pessoas? Haverá múltiplos serviços?
5. Existe necessidade de rastreabilidade total de eventos? (event sourcing)
6. Quais integrações externas existem? (APIs, filas, arquivos, mercado, bancos)
7. Qual o ambiente de execução? (AWS, GCP, Azure, on-prem, Kubernetes, serverless)

### 3.2 Matriz de decisão arquitetural

| Cenário | Recomendação |
|---|---|
| CRUD simples, poucos casos de uso, prazo curto | **Camadas simples** (API → Application → Infrastructure) ou **Vertical Slice** enxuto |
| Domínio com regras ricas e várias integrações | **Hexagonal (Ports & Adapters)** + DDD tático |
| Muitas features independentes, equipe cresce rápido, baixo acoplamento entre casos de uso | **Vertical Slice Architecture** (opcionalmente com núcleo de domínio compartilhado) |
| Leitura e escrita com requisitos muito diferentes | **CQRS** (leitura otimizada separada da escrita) |
| Necessidade de auditoria total, reconstrução de estado, análise temporal | **Event Sourcing** (com CQRS) — apenas se justificado |
| Alta frequência/baixa latência (ex.: roteamento de ordens, HFT) | **Hexagonal** enxuto, sem camadas de abstração desnecessárias, hot path sem alocações, comandos diretos |
| Fluxos distribuídos com consistência eventual | **Eventos + Outbox + Saga/Process Manager** |

**Combinações comuns e válidas:**

- **Hexagonal + CQRS + Command/Handlers** → padrão recomendado para serviços de negócio com regras ricas.
- **Vertical Slice + Command/Handlers** → recomendado para APIs com muitos casos de uso independentes.
- **Hexagonal + Vertical Slice** → núcleo de domínio compartilhado e *slices* por caso de uso na camada de aplicação.

> **Monólito modular primeiro.** Comece com um monólito modular com fronteiras claras (módulos = futuros serviços). Só extraia microsserviços quando houver motivo concreto (escala independente, ciclo de deploy, isolamento de falha, equipe).

### 3.3 Estrutura de solução — Hexagonal (referência)

```
src/
├── MyCompany.Orders.Domain/            # Entidades, VOs, agregados, eventos de domínio, portas de domínio
├── MyCompany.Orders.Application/       # Casos de uso: commands, queries, handlers, portas (interfaces), DTOs
├── MyCompany.Orders.Infrastructure/    # Adaptadores: EF Core/Dapper, Redis, Kafka/SQS, HTTP clients
├── MyCompany.Orders.Api/               # Adaptador de entrada: Minimal APIs/Controllers, auth, middlewares
└── MyCompany.Orders.Contracts/         # (opcional) Contratos públicos: eventos de integração, DTOs de API
tests/
├── MyCompany.Orders.Domain.Tests/
├── MyCompany.Orders.Application.Tests/
├── MyCompany.Orders.Infrastructure.Tests/   # Testcontainers
├── MyCompany.Orders.Api.Tests/              # WebApplicationFactory
└── MyCompany.Orders.Architecture.Tests/     # NetArchTest / ArchUnitNET
docs/
├── adr/
├── glossary.md
└── architecture.md
```

**Regras de dependência:**

```
Api ──► Application ──► Domain
Infrastructure ──► Application ──► Domain
Domain  ✗ não depende de nada (exceto BCL e abstrações mínimas)
```

- Valide as regras com **testes de arquitetura** (NetArchTest ou ArchUnitNET) no CI.

### 3.4 Estrutura — Vertical Slice (referência)

```
src/MyCompany.Orders.Api/
├── Features/
│   ├── PlaceOrder/
│   │   ├── PlaceOrderCommand.cs
│   │   ├── PlaceOrderHandler.cs
│   │   ├── PlaceOrderValidator.cs
│   │   ├── PlaceOrderEndpoint.cs
│   │   └── PlaceOrderResponse.cs
│   ├── CancelOrder/
│   └── GetOrderById/
├── Domain/            # Núcleo compartilhado (agregados, VOs) — mantido desacoplado
├── Infrastructure/    # Persistência, mensageria, integrações
└── Shared/            # Cross-cutting: behaviors, erros, extensões
```

- Cada *slice* contém tudo de um caso de uso (endpoint, comando, handler, validação, resposta).
- **Não** compartilhe código entre slices "por conveniência". Reaproveite via **domínio** ou via **componentes genéricos de `Shared`** — nunca um slice chamando outro.

### 3.5 CQRS e Command/Handlers

- **Command**: intenção de mudar estado. Retorna `Result` (sucesso/erro) e, no máximo, um identificador.
- **Query**: leitura, sem efeitos colaterais. Pode usar um modelo de leitura otimizado (Dapper, projeções, views, cache).
- **Handler**: um handler por comando/query. Orquestra o caso de uso; **a regra de negócio fica no domínio**.
- **Pipeline/Behaviors** para preocupações transversais: validação, logging, transação, idempotência, métricas, autorização.
- **Mediator:** avalie entre (a) dispatcher próprio e leve, (b) biblioteca com source generators (ex.: `Mediator`, `Wolverine`) ou (c) MediatR — **verifique o licenciamento vigente** antes de adotar. Registre a escolha em ADR.
- Em hot paths de baixa latência, **evite mediator em runtime com reflexão**; invoque o handler diretamente.

```csharp
/// <summary>
/// Comando para registrar uma nova ordem. Imutável e sem lógica.
/// </summary>
public sealed record PlaceOrderCommand(
    Guid ClientId,
    string Ticker,
    decimal Quantity,
    decimal Price,
    OrderSide Side);

/// <summary>
/// Handler do caso de uso "PlaceOrder". Orquestra: carrega dependências,
/// delega as regras ao agregado <see cref="Order"/> e persiste via porta.
/// </summary>
public sealed class PlaceOrderHandler : ICommandHandler<PlaceOrderCommand, Result<OrderId>>
{
    private readonly IOrderRepository _orders;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _clock;

    public PlaceOrderHandler(IOrderRepository orders, IUnitOfWork unitOfWork, TimeProvider clock)
    {
        _orders = orders;
        _unitOfWork = unitOfWork;
        _clock = clock;
    }

    public async Task<Result<OrderId>> Handle(PlaceOrderCommand command, CancellationToken ct)
    {
        // A criação valida invariantes dentro do domínio; o handler não decide regra de negócio.
        var orderResult = Order.Place(
            new ClientId(command.ClientId),
            Ticker.Create(command.Ticker),
            Quantity.Create(command.Quantity),
            Money.Create(command.Price, Currency.BRL),
            command.Side,
            _clock.GetUtcNow());

        if (orderResult.IsFailure)
            return Result.Failure<OrderId>(orderResult.Error);

        await _orders.AddAsync(orderResult.Value, ct);
        await _unitOfWork.CommitAsync(ct);

        return Result.Success(orderResult.Value.Id);
    }
}
```

### 3.6 Checklist de bootstrap

- [ ] `global.json`, `Directory.Build.props`, `Directory.Packages.props` (Central Package Management)
- [ ] `.editorconfig` + analyzers (`Roslynator`, `SonarAnalyzer`, `StyleCop` opcional) com `TreatWarningsAsErrors`
- [ ] `<Nullable>enable</Nullable>` e `<ImplicitUsings>` conforme padrão do projeto
- [ ] Health checks (`/health/live`, `/health/ready`)
- [ ] OpenTelemetry (traces, métricas, logs) + logging estruturado (Serilog ou `ILogger` com OTLP)
- [ ] Dockerfile multi-stage + `docker-compose` para dependências locais
- [ ] CI com build, testes, análise estática, cobertura e testes de arquitetura
- [ ] `docs/adr/0001-record-architecture-decisions.md`
- [ ] `docs/glossary.md`
- [ ] `README.md` com como rodar, testar e contribuir

---

## 4. Reaproveitamento de código e domínio desacoplado

### 4.1 Reuso

1. **Procure antes de criar:** busque no repositório, em pacotes internos e em `Shared`/`BuildingBlocks`.
2. **Extraia quando houver 3 usos reais** (regra dos três). Duas duplicações podem ser aceitáveis; abstrações prematuras custam mais.
3. **Biblioteca compartilhada interna** (NuGet privado) para: building blocks de DDD (`Entity`, `AggregateRoot`, `ValueObject`, `Result`), observabilidade, resiliência, autenticação, contratos de eventos, extensões comuns.
4. **Versione semanticamente** (SemVer) e evite *breaking changes* sem ADR.
5. **Não compartilhe entidades de domínio entre serviços.** Compartilhe **contratos** (eventos de integração, DTOs de API) em pacotes `*.Contracts`.
6. Reuso **não pode** quebrar o desacoplamento: pacotes compartilhados não podem puxar infraestrutura para dentro do domínio.

### 4.2 Domínio desacoplado

- O projeto `Domain` **não referencia**: EF Core, ASP.NET, Kafka/SQS SDKs, Redis, Newtonsoft/System.Text.Json (salvo atributos inevitáveis — evite), Serilog, MediatR.
- Persistência é um **detalhe**: o domínio define a **porta** (`IOrderRepository`); a infraestrutura implementa.
- Eventos de domínio são **objetos simples** (`record`), sem dependência de transporte. A conversão para eventos de integração ocorre na camada de aplicação/infra.
- Tempo, aleatoriedade e identificadores entram por abstração (`TimeProvider`, `IIdGenerator`) para facilitar testes.
- Mapeamento: use **configurações de mapeamento na infraestrutura** (`IEntityTypeConfiguration<T>`), nunca atributos de ORM no domínio.

---

## 5. Decisões de plataforma

> **Regra geral:** os padrões abaixo são **defaults**, não dogmas. Sempre avalie a melhor opção para o caso concreto, comparando **custo × volume × necessidade**, e documente em ADR (contexto, alternativas, decisão, consequências).

### 5.1 Banco de dados

**Default: PostgreSQL.**

| Necessidade | Opção a avaliar |
|---|---|
| Transacional relacional geral, JSONB, extensões, custo baixo | **PostgreSQL** (default) |
| Séries temporais / market data / telemetria | TimescaleDB (extensão PG), ClickHouse, InfluxDB |
| Busca textual avançada / analytics de logs | OpenSearch / Elasticsearch |
| Documentos com schema muito variável, escrita massiva simples | MongoDB, DynamoDB |
| Chave-valor com latência de milissegundos e escala massiva (AWS) | DynamoDB |
| Grafos de relacionamento | Neo4j, Apache AGE (PG) |
| Analytics / DW | BigQuery, Redshift, ClickHouse, Snowflake |
| Legado/ecossistema corporativo já padronizado | SQL Server, Oracle (se imposto) |

**Boas práticas (PostgreSQL):**

- Migrações versionadas (EF Core Migrations, DbUp ou Flyway) — nunca alterar schema manualmente.
- Chaves: prefira `uuid` v7 (ordenável) ou `bigint identity`; evite `uuid` v4 como PK clusterizada em tabelas muito grandes.
- Valores monetários: `numeric(p,s)` — **nunca `float`/`double`**; em C#, `decimal`.
- Datas: `timestamptz` e sempre UTC.
- Índices guiados por consultas reais (`EXPLAIN (ANALYZE, BUFFERS)`); evite índices redundantes.
- Particione tabelas de alto volume (por data/tenant) quando necessário.
- Connection pooling (Npgsql pooling; PgBouncer se muitas instâncias).
- **EF Core** para escrita/agregados; **Dapper** (ou SQL direto) para leituras de alta performance e relatórios.
- Evite N+1: `Include` consciente, projeções (`Select`) e `AsNoTracking` em leituras.
- Locks e concorrência: **otimistic concurrency** (`xmin`/rowversion) por padrão.

### 5.2 Cache

**Default: Redis.**

| Necessidade | Opção a avaliar |
|---|---|
| Cache distribuído, TTL, estruturas de dados, pub/sub, locks, rate limit | **Redis** (default) — Valkey/ElastiCache/Memorystore conforme nuvem |
| Dados pequenos, imutáveis, leitura extremamente quente, instância única | **`IMemoryCache`** / `HybridCache` (.NET) |
| Combinação L1 (memória) + L2 (distribuído) com proteção contra *stampede* | **`HybridCache`** com Redis como L2 |
| Cache HTTP/edge, conteúdo estático | CDN (CloudFront, Cloudflare), `ResponseCaching`/`OutputCache` |
| Chave-valor persistente com baixa latência | DynamoDB + DAX, Aerospike |

**Boas práticas:**

- Padrão **cache-aside** por default; defina **TTL sempre** e estratégia de invalidação explícita.
- Proteção contra **cache stampede** (`HybridCache`, locks, *jitter* no TTL).
- Chaves padronizadas: `{service}:{entity}:{id}:{version}`.
- **Nunca** cache como fonte de verdade. A perda do cache não pode quebrar a consistência.
- Não cacheie dados sensíveis sem criptografia e sem avaliação de risco.
- Monitore *hit ratio*, latência e evictions.

### 5.3 Mensageria, eventos e event sourcing

> **Distinção importante:** *event-driven* (comunicação por eventos), *event streaming* (log distribuído) e *event sourcing* (eventos como fonte da verdade do estado) são coisas diferentes. **Não adote event sourcing por padrão** — apenas quando houver necessidade real (auditoria total, reconstrução temporal, domínio naturalmente baseado em eventos).

**Avalie sempre Kafka vs. AWS SQS/SNS (ou equivalente), ponderando custo × volume × necessidade:**

| Critério | Kafka (MSK/Confluent/self-hosted) | AWS SQS + SNS |
|---|---|---|
| Modelo | Log distribuído, retenção, replay | Fila (SQS) / pub-sub (SNS), mensagem consumida e removida |
| Volume | Alto/muito alto (milhões msg/s), throughput sustentado | Baixo a alto, escala elástica gerenciada |
| Ordenação | Por partição (chave) | FIFO (SQS FIFO / SNS FIFO) com limites de throughput |
| Replay / reprocessamento | **Nativo** (offset, retenção) | Limitado (DLQ, redrive; archive/replay em EventBridge) |
| Múltiplos consumidores independentes | **Consumer groups** nativos | SNS → múltiplas SQS (fan-out) |
| Event sourcing / CDC / streaming analytics | **Ideal** | Não ideal |
| Operação | Maior complexidade (ou custo de serviço gerenciado) | **Baixíssima** (serverless) |
| Custo em baixo volume | Alto (cluster mínimo) | **Baixo** (pay-per-use) |
| Custo em volume muito alto e constante | **Competitivo** | Pode ficar caro |
| Latência | Muito baixa | Baixa, porém maior variabilidade |

**Heurística de partida:**

- **Baixo/médio volume, workflows simples, equipe pequena, AWS** → **SNS + SQS** (ou EventBridge).
- **Alto volume, replay, múltiplos consumidores, streaming, CDC, event sourcing** → **Kafka**.
- **Interno ao serviço/monólito modular** → mediator/channels em memória + **Outbox** quando precisar de garantia.
- Outras opções a considerar: **RabbitMQ** (roteamento complexo, baixa/média escala), **Azure Service Bus**, **Google Pub/Sub**, **NATS**, **EventBridge**.

**Padrões obrigatórios para mensageria confiável:**

- **Transactional Outbox** (e **Inbox** quando necessário) para publicar eventos de forma atômica com a transação de negócio.
- **Idempotência** em todos os consumidores (chave de idempotência / deduplicação).
- **At-least-once** como premissa; projete para reentrega.
- **DLQ** com monitoramento e procedimento de reprocessamento.
- **Retry com backoff exponencial + jitter**; limite máximo de tentativas.
- **Versionamento de eventos** (schema registry/Protobuf/Avro/JSON com versão) e compatibilidade retroativa.
- Nomenclatura: eventos no passado (`OrderPlaced`), comandos no imperativo (`PlaceOrder`).
- **Correlation ID / Trace ID** propagado em todas as mensagens.
- Em Kafka: chave de partição escolhida para garantir ordenação onde necessário; cuidado com *hot partitions*.

**Event Sourcing (se justificado):**

- Event store com versionamento otimista por *stream*.
- **Snapshots** para streams longos.
- **Projeções** assíncronas e reconstruíveis para o lado de leitura (CQRS).
- Estratégia de **upcasting** para evolução de eventos.
- Avalie Marten (PostgreSQL), EventStoreDB ou Kafka como log — sempre com ADR.

### 5.4 Outras decisões de plataforma

- **Hospedagem:** avalie Kubernetes, ECS/Fargate, App Runner, Cloud Run, Lambda/Functions conforme perfil de carga e custo.
- **Gateway/API Management:** Apigee, AWS API Gateway, YARP, Kong — conforme ecossistema.
- **Segredos:** AWS Secrets Manager / GCP Secret Manager / Vault — **nunca** em código ou repositório.
- **IaC:** Terraform ou Pulumi (ou CDK); infraestrutura versionada.

---

## 6. Convenções C# / .NET

### 6.1 Nomenclatura

| Elemento | Convenção | Exemplo |
|---|---|---|
| Namespace, classe, record, struct, enum, método, propriedade, evento | `PascalCase` | `OrderService`, `PlaceAsync` |
| Interface | `I` + `PascalCase` | `IOrderRepository` |
| Parâmetro, variável local | `camelCase` | `orderId` |
| Campo privado | `_camelCase` | `_orders` |
| Constante | `PascalCase` | `MaxRetryCount` |
| Método assíncrono | sufixo `Async` (exceto handlers/endpoints por convenção) | `GetByIdAsync` |
| Genéricos | `T` ou `TEntity` descritivo | `TRequest`, `TResponse` |

- Arquivos: **um tipo público por arquivo**, nome do arquivo = nome do tipo.
- Booleanos com prefixo `Is`, `Has`, `Can`, `Should`.
- Nomes **reveladores de intenção**; evite abreviações.

### 6.2 Linguagem

- **Nullable reference types habilitado** e respeitado; sem `!` (null-forgiving) sem justificativa.
- Prefira **`record`** para DTOs, comandos, queries e eventos; **`sealed`** por padrão em classes concretas.
- Use **primary constructors**, *collection expressions*, *pattern matching* e *file-scoped namespaces* conforme a versão do projeto.
- **`async/await` de ponta a ponta.** Nunca `.Result`, `.Wait()` ou `.GetAwaiter().GetResult()`.
- **Sempre propague `CancellationToken`** em operações de I/O.
- `ValueTask` somente quando medido e justificado.
- `IReadOnlyList<T>`/`IReadOnlyCollection<T>` em retornos; evite expor `List<T>` mutável.
- `decimal` para valores monetários e quantidades financeiras; **nunca** `double`/`float`.
- `DateTimeOffset`/`TimeProvider` e **UTC** para datas; nunca `DateTime.Now`.
- Use `StringComparison` explícito; `nameof` em vez de strings mágicas.
- Evite *magic numbers/strings*: constantes ou `Options`.
- `using` / `await using` para recursos descartáveis.
- **LINQ** para clareza; evite em hot paths com alocação sensível.

### 6.3 Tratamento de erros

- **Erros esperados de negócio → `Result<T>`** com erro tipado (código + mensagem). Não use exceção.
- **Erros inesperados → exceções**, tratadas por middleware global que converte para `ProblemDetails` (RFC 9457/7807).
- Nunca engula exceções (`catch {}` vazio). Nunca `catch (Exception)` sem relançar ou registrar com contexto.
- Exceções customizadas somente quando agregam significado.
- Não exponha *stack traces* ou detalhes internos ao cliente.

```csharp
/// <summary>
/// Representa o resultado de uma operação, evitando exceções para falhas esperadas de negócio.
/// </summary>
public readonly record struct Error(string Code, string Message);
```

### 6.4 Injeção de dependência e configuração

- Injeção por **construtor**; registros por módulo via métodos de extensão (`AddOrdersModule(...)`).
- Lifetimes corretos: `Scoped` (padrão para casos de uso/DbContext), `Singleton` (stateless/thread-safe), `Transient` (leve e sem estado).
- **Options pattern** (`IOptions<T>`, `IOptionsMonitor<T>`) com **validação no startup** (`ValidateOnStart`).
- Configuração por ambiente; segredos fora do repositório.

### 6.5 APIs

- **Minimal APIs** (com `MapGroup`) ou Controllers conforme o padrão do projeto — seja consistente.
- Versionamento explícito (`/v1/...`); contratos estáveis e retrocompatíveis.
- Verbos e status HTTP corretos; **`ProblemDetails`** para erros.
- **Validação** na borda (FluentValidation ou DataAnnotations) + **invariantes no domínio**.
- **Idempotência** em operações críticas (header `Idempotency-Key`).
- Paginação por cursor para coleções grandes; `limit` máximo definido.
- **OpenAPI** gerado e publicado; exemplos nos contratos.
- Nunca exponha entidades de domínio diretamente; use DTOs/contratos.
- Rate limiting, CORS restritivo, `HTTPS` obrigatório, headers de segurança.

### 6.6 Persistência

- Repositório **por agregado** (não por tabela); interface na camada de Application/Domain, implementação na Infrastructure.
- **Unit of Work** / transação por caso de uso.
- Consultas de leitura: projeções diretas para DTO (sem carregar agregados).
- **Sem lógica de negócio em stored procedures** ou triggers (exceto justificativa documentada).
- Migrações revisadas em PR e aplicadas via pipeline; estratégias *expand/contract* para zero downtime.

### 6.7 Resiliência

- `Microsoft.Extensions.Http.Resilience` / **Polly v8**: *timeout*, *retry com jitter*, *circuit breaker*, *bulkhead*, *hedging* quando aplicável.
- **Timeouts em toda chamada externa.** Nunca chamadas sem limite.
- `HttpClient` via `IHttpClientFactory` (typed/named clients).
- Degradação graciosa (fallbacks) e *feature flags* para mitigação.

### 6.8 Concorrência e performance

- Meça antes de otimizar (**BenchmarkDotNet**, `dotnet-counters`, `dotnet-trace`).
- Evite alocações no *hot path*: `Span<T>`, `ArrayPool<T>`, `ObjectPool<T>`, `stackalloc`, `struct` quando justificado.
- Use `System.Threading.Channels` para pipelines produtor/consumidor.
- Cuidado com *thread-safety*; prefira estruturas imutáveis ou `Concurrent*`.
- `System.Text.Json` com source generators em cenários críticos.
- Em sistemas de latência ultrabaixa: evitar GC pressure, pré-alocar, afinar `ServerGC`/`ConcurrentGC`, isolar threads críticas e **documentar** as decisões.

---

## 7. Observabilidade

- **Logs estruturados** (JSON) com `ILogger`/Serilog; *message templates*, nunca interpolação de string em logs.
- Níveis corretos: `Trace/Debug` (diagnóstico), `Information` (eventos de negócio relevantes), `Warning` (anomalia recuperável), `Error` (falha), `Critical` (indisponibilidade).
- **Nunca logar** dados sensíveis (senhas, tokens, documentos, cartões, dados pessoais não mascarados).
- **OpenTelemetry** para traces, métricas e logs; propague `traceparent` e *correlation ID*.
- Métricas de negócio e técnicas (latência p50/p95/p99, throughput, erros, saturação, tamanho de filas, lag de consumidores).
- Health checks (*liveness* e *readiness*), alertas acionáveis e *runbooks*.
- Auditoria de operações críticas (quem, o quê, quando) de forma imutável.

---

## 8. Segurança

- **OWASP Top 10 / ASVS** como baseline.
- Autenticação/autorização: **OAuth 2.0 / OIDC / JWT**; autorização baseada em *policies*/claims; princípio do menor privilégio.
- Valide e sanitize **toda** entrada; use consultas parametrizadas (nunca concatenar SQL).
- Segredos em cofre; rotação periódica; nunca em logs, código ou imagens Docker.
- Criptografia em trânsito (TLS) e em repouso; dados sensíveis/PII com mascaramento e minimização (LGPD).
- Dependências: `dotnet list package --vulnerable`, Dependabot/Renovate, SBOM, *scan* de imagens.
- Containers: imagem mínima, usuário não-root, *read-only filesystem* quando possível.
- Proteja contra *replay*, *race conditions* e *double-spend* em fluxos financeiros (idempotência + concorrência otimista).

---

## 9. Testes

**Pirâmide:** muitos testes de unidade → alguns de integração → poucos end-to-end.

| Tipo | Ferramentas | Escopo |
|---|---|---|
| Unidade | xUnit, FluentAssertions (ou Shouldly), NSubstitute/Moq | Domínio e handlers, sem I/O |
| Integração | **Testcontainers** (PostgreSQL, Redis, Kafka/LocalStack), `WebApplicationFactory` | Infra real em contêiner |
| Contrato | Pact, testes de schema | Integrações entre serviços |
| Arquitetura | NetArchTest / ArchUnitNET | Regras de dependência e camadas |
| Performance | BenchmarkDotNet, k6, NBomber | Hot paths e carga |
| Mutação (opcional) | Stryker.NET | Qualidade dos testes |

**Regras:**

- Padrão **Arrange-Act-Assert**; um conceito por teste; nomes descritivos (`Place_WhenQuantityIsZero_ReturnsFailure`).
- Testes **determinísticos**: sem relógio real, sem rede externa, sem ordem de execução.
- Use *builders*/*object mothers* para dados de teste.
- **Domínio:** cobertura alta e foco em invariantes. Não persiga % cega; priorize risco.
- Todo bug corrigido ganha um teste de regressão.
- Não teste detalhes de implementação; teste comportamento.
- Evite *mocks* do que você não possui (ex.: EF Core DbContext) — prefira Testcontainers.

---

## 10. Qualidade, versionamento e entrega

### 10.1 Git

- **Trunk-based** ou **GitHub Flow** com branches curtas.
- Branches: `feat/...`, `fix/...`, `chore/...`, `refactor/...`, `docs/...`.
- **Conventional Commits** em inglês (US), ou no idioma que o projeto já usa para commits: `feat(orders): add order cancellation`.
- PRs pequenos, com descrição do "porquê", evidência de testes e link para ADR/issue.
- Nunca commitar segredos, binários ou `bin/obj`.

### 10.2 CI/CD

- Pipeline: restore → build → analyzers → testes → cobertura → *scan* de vulnerabilidades → publicação de artefato/imagem → deploy.
- **Build reprodutível**, imagens versionadas e imutáveis.
- Deploy progressivo (canary/blue-green) e rollback simples.
- Migrações de banco automatizadas e compatíveis com a versão anterior.

### 10.3 Documentação

- **ADR** (Architecture Decision Record) para toda decisão relevante (banco, cache, mensageria, arquitetura, bibliotecas).
- `README` atualizado; `docs/architecture.md` com diagramas (C4/Mermaid).
- Contratos de API (OpenAPI) e de eventos documentados.
- Glossário de domínio (`docs/glossary.md`).

**Template de ADR:**

```markdown
# ADR-000X: <Título>

- Status: Proposto | Aceito | Substituído por ADR-XXXX
- Data: AAAA-MM-DD

## Contexto
Qual problema e quais restrições (volume, custo, latência, equipe)?

## Alternativas consideradas
1. Opção A — prós/contras
2. Opção B — prós/contras

## Decisão
Opção escolhida e por quê.

## Consequências
Impactos positivos, negativos e riscos mitigados.
```

---

## 11. Checklist final do agente (antes de entregar)

- [ ] O código está em **inglês (US)**. Comentários, commits e PRs estão em inglês (US), ou no idioma que o projeto já usa naquele artefato.
- [ ] O **domínio está desacoplado** (sem referências a infraestrutura).
- [ ] Verifiquei **reuso** antes de criar código novo.
- [ ] Escolhas de **banco/cache/mensageria** foram avaliadas (custo × volume × necessidade) e registradas em ADR quando relevante.
- [ ] Nullable habilitado, `CancellationToken` propagado, sem `.Result`/`.Wait()`.
- [ ] Erros de negócio via `Result`; exceções tratadas globalmente.
- [ ] Valores monetários em `decimal`; datas em UTC via `TimeProvider`.
- [ ] Logs estruturados, sem dados sensíveis; traces/métricas considerados.
- [ ] Testes de unidade (e de integração quando há I/O) incluídos e passando.
- [ ] Sem segredos, sem código comentado, sem `TODO` sem issue associada.
- [ ] Perguntei ao usuário sobre **qualquer termo de domínio ou decisão ambígua**.