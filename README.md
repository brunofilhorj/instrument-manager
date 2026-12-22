# Instrument Manager

Base consolidada de instrumentos financeiros (renda variável, renda fixa e fundos). Cada fonte grava claims. O valor publicado é derivado por survivorship e pode ser recalculado. O `instrument_id` é um UUID v7 nosso; qualquer código externo resolve pela tabela de aliases.

Na Fase 0 o caminho é Inoa, Landing, Normalizer, Master e Query API, para ações, units, BDRs, FIIs, ETFs e CDB. O desenho completo está em [`docs/spec/`](docs/spec/) (índice em [`docs/README.md`](docs/README.md)).

![Fluxo de dados: das fontes ao consumidor, com a identidade resolvida](docs/diagrams/fluxo-de-dados.png)

O conector entrega o payload bruto. O Landing guarda o lote imutável. O Normalizer mapeia para claims e resolve o instrumento pelos aliases. O Master aplica a survivorship por campo e publica a mudança pela outbox. A Query API lê o modelo consolidado por `instrument_id` ou por alias. Preço, estratégia e prateleira entram depois, como faceta, e o Instrument Manager não chama o sistema de origem.

## Projetos

| Projeto | Papel |
| --- | --- |
| [InstrumentManager.Contracts](src/InstrumentManager.Contracts/README.md) | Eventos e DTOs. É o que um consumidor referencia. |
| [InstrumentManager.Domain](src/InstrumentManager.Domain/README.md) | Modelo canônico, identidade e survivorship, sem I/O. |
| [InstrumentManager.Sources](src/InstrumentManager.Sources/README.md) | Adaptador por transporte e mapeador por formato. |
| [InstrumentManager.Messaging](src/InstrumentManager.Messaging/README.md) | Produtor e consumidor Kafka, retentativa e DLQ, compartilhados pelos hosts. |
| [InstrumentManager.Telemetry](src/InstrumentManager.Telemetry/README.md) | OpenTelemetry dos hosts e trace do lote do Landing à publicação. |
| [InstrumentManager.Landing](src/InstrumentManager.Landing/README.md) | Payload bruto imutável, para auditoria e replay. |
| [InstrumentManager.Normalizer](src/InstrumentManager.Normalizer/README.md) | Claims canônicos e resolução de identidade. |
| [InstrumentManager.Master](src/InstrumentManager.Master/README.md) | Claims, campo consolidado, histórico e outbox. |
| [InstrumentManager.Query.Api](src/InstrumentManager.Query.Api/README.md) | Consulta por `instrument_id` e por alias. |
| [InstrumentManager.Admin.Api](src/InstrumentManager.Admin.Api/README.md) | Registry da configuração, com aprovação por quatro olhos. |
| InstrumentManager.Quality | Issues de curadoria, SLA, notificações e relatório Shadow. |
| [InstrumentManager.Admin.Web](src/InstrumentManager.Admin.Web/README.md) | Interface de curadoria (React e TypeScript). |

Testes: [Domain](tests/InstrumentManager.Domain.Tests/README.md), [Sources](tests/InstrumentManager.Sources.Tests/README.md) e [integração](tests/InstrumentManager.Integration.Tests/README.md).

```text
InstrumentManager.slnx
AGENTS.md
README.md
docs/spec/          desenho
docs/diagrams/      fluxo de dados
samples/            payloads do Inoa e da Nelogica
src/
tests/
```

## Desenvolvimento local

Pré-requisitos: SDK do .NET 10 e Docker. Os testes de integração sobem o PostgreSQL com Testcontainers, então o Docker precisa estar rodando.

```bash
dotnet build InstrumentManager.slnx
```

Suíte completa, unitários e integração:

```bash
dotnet test InstrumentManager.slnx
```

Só os unitários, sem Docker:

```bash
dotnet test tests/InstrumentManager.Domain.Tests
dotnet test tests/InstrumentManager.Sources.Tests
dotnet test tests/InstrumentManager.Contracts.Tests
```

Da Admin.Web, com Node 24:

```bash
cd src/InstrumentManager.Admin.Web && npm ci && npm test && npm run build
```

O teste que cobre os critérios de saída da Fase 0 com os samples reais é o `PhaseZeroExitCriteriaTests`:

```bash
dotnet test tests/InstrumentManager.Integration.Tests --filter FullyQualifiedName~PhaseZeroExitCriteriaTests
```

### Subir tudo com docker compose

O `docker-compose.yml` sobe o PostgreSQL, o Landing, o Normalizer, o Master e a Query API. O Landing lê payloads do Inoa em `./data/inbox/inoa` e da Nelogica em `./data/inbox/nelogica`.

Da Fase 1 sobem também o Kafka (um broker em modo KRaft), o Confluent Schema Registry e o coletor OpenTelemetry. O serviço `kafka-init` cria os tópicos `im.*` e as respectivas `.dlq` com a retenção e a compactação da decisão 6 do [design da Fase 1](.kiro/specs/fase-1-confianca/design.md) ([`ops/kafka/create-topics.sh`](ops/kafka/create-topics.sh)) e termina. Sobem ainda a Admin.Api, o Quality e a Admin.Web, com o login pelo emissor local. Os hosts mandam traces e métricas por OTLP ao coletor, que entrega as métricas ao Prometheus e os traces ao Jaeger. O Grafana lê os dois e já sobe com os painéis (Fontes, Curadoria, Shadow, Kafka e DLQ) e as regras de alerta de [`ops/grafana/`](ops/grafana), na pasta *Instrument Manager*. Um lote vira um trace só, do `landing store` à publicação no Kafka; procure pelo serviço `landing` no Jaeger ou na fonte Jaeger do Grafana.

| Serviço | Endereço na máquina |
| --- | --- |
| Query API | `http://localhost:5181` |
| Admin.Web | `http://localhost:5195` |
| Admin.Api | `http://localhost:5191` |
| Quality | `http://localhost:5193` |
| PostgreSQL | `localhost:5433` |
| Kafka | `localhost:9092` (entre contêineres, `kafka:29092`) |
| Schema Registry | `http://localhost:8081` (compatibilidade padrão `BACKWARD`) |
| Coletor OTLP | `localhost:4317` (gRPC) e `localhost:4318` (HTTP) |
| Grafana | `http://localhost:3000` (leitura anônima; admin com a senha do `.env`) |
| Prometheus | `http://localhost:9090` |
| Jaeger | `http://localhost:16686` |

Fora a Query API, as portas ficam só na interface local da máquina.

A senha do PostgreSQL não fica no repositório. Ela vem do `.env` na raiz, que o Git ignora. Crie uma vez, com um valor aleatório:

```bash
echo "POSTGRES_PASSWORD=$(openssl rand -hex 16)" > .env
```

A do admin do Grafana também. Quem já tem o `.env` acrescenta só esta linha:

```bash
echo "GRAFANA_ADMIN_PASSWORD=$(openssl rand -hex 16)" >> .env
```

```bash
docker compose up -d --build
```

```bash
mkdir -p data/inbox/inoa && cp samples/inoa/cdb-cdbr260086u.json data/inbox/inoa/
```

Em poucos segundos o CDB está na Query API. No compose o ambiente é `Local`: peça um token e use-o na chamada.

```bash
TOKEN=$(curl -s -X POST http://localhost:5181/local/token -H "Content-Type: application/json" -d '{"user":"reader"}' | python3 -c "import sys,json; print(json.load(sys.stdin)['access_token'])")
curl -H "Authorization: Bearer $TOKEN" "http://localhost:5181/instruments/by-alias?idType=CETIP_CODE&idValue=CDBR260086U"
```

O PostgreSQL fica exposto só em `localhost:5433`, com usuário `postgres`, a senha do `.env` e o banco `instrument_manager`. A senha vale a partir da primeira subida, quando o volume do banco é criado: se trocar o `.env` depois, zere o volume. Um arquivo só é lido de novo se o conteúdo mudar. Para zerar o banco e os payloads gravados:

```bash
docker compose down -v
```

### Resolver um conflito pela Admin.Web

O script cria um CDB novo com 110% do CDI pelo Inoa e 112% por uma fonte fictícia. Ele fica Pending e abre issue. O código CETIP precisa ser novo a cada vez; o script para e religa o Master.

```bash
./scripts/cdb-conflict.sh CDB126TESTE1
```

1. Abra `http://localhost:5195` e entre como `curator`.
2. Na fila, abra `fixedIncome.indexPercent`, escolha `110` (inoa) e clique em Decidir.
3. Em poucos segundos o CDB sai de Pending na Query API, com `indexPercent` 110 (o `TOKEN` é o do exemplo acima):

```bash
curl -H "Authorization: Bearer $TOKEN" "http://localhost:5181/instruments/by-alias?idType=CETIP_CODE&idValue=CDB126TESTE1"
```

O conflito segura o grupo da taxa inteiro, mas só `fixedIncome.indexPercent`, o campo que diverge, abre issue. A decisão libera os outros campos do grupo junto.

### Mudar o modo de uma fonte pela Admin.Web

1. Entre como `admin`, abra Fontes, escolha a fonte e clique em Propor mudança. Ajuste os alvos e o modo, informe o motivo e envie para aprovação.
2. Saia e entre como `approver`. Em Aprovações, compare a proposta com o perfil vigente e aprove, ou rejeite com motivo.
3. A versão aprovada aparece como vigente na página da fonte e em `GET /registry/items/SourceProfile/<fonte>/active` da Admin.Api.

O Normalizer aplica o modo novo em poucos segundos, aos arquivos que chegarem depois. Com o Inoa em `Off`, por exemplo, um CDB novo não entra no cadastro. O que já foi ingerido não muda.

### Subir os hosts com dotnet run

Cada host lê a própria connection string (`ConnectionStrings__Landing`, `__Normalizer`, `__Master` e `__Query`) e cria o schema que lhe cabe ao iniciar. Todos apontam para o mesmo banco. O Normalizer aplica identidade e `candidate_inbox`; o Master espera esses diários e aplica só o schema de escrita. No `dotnet run`, suba Landing e Normalizer antes do Master.

```bash
docker run -d --name im-postgres -e POSTGRES_PASSWORD=postgres -e POSTGRES_DB=instrument_manager -p 5432:5432 postgres:16-alpine
```

```bash
export IM_DB="Host=localhost;Port=5432;Database=instrument_manager;Username=postgres;Password=postgres"
```

```bash
ConnectionStrings__Landing="$IM_DB" dotnet run --project src/InstrumentManager.Landing
```

```bash
ConnectionStrings__Normalizer="$IM_DB" dotnet run --project src/InstrumentManager.Normalizer
```

```bash
ConnectionStrings__Master="$IM_DB" dotnet run --project src/InstrumentManager.Master
```

```bash
ConnectionStrings__Query="$IM_DB" dotnet run --project src/InstrumentManager.Query.Api --launch-profile http
```

A Query API fica em `http://localhost:5181`, por exemplo `GET /instruments/by-alias?idType=TICKER&idValue=ENBR3F`. As três APIs (Query, Admin.Api e Quality) exigem JWT. No ambiente `Local` (launch profile `http` e compose), `POST /local/token` com `{ "user": "reader" | "curator" | "approver" | "admin" }` devolve o Bearer. Sem credencial a resposta é `401`; papel insuficiente ou audiência `partner:…` é `403`. Em dev, stag e prod o emissor é o Amazon Cognito (`Authentication:Authority` e `Authentication:Audience`); o token precisa da claim `audience` (`internal` ou `partner:<id>`) e dos papéis como grupos. O payload bruto vai para `data/raw` dentro de cada host (`Landing:StoragePath`, `Normalizer:StoragePath` e `Master:StoragePath`); para o Normalizer e o Master lerem o que o Landing gravou, os três precisam apontar para a mesma pasta.

Para recalcular o consolidado a partir de um lote do Landing:

```bash
ConnectionStrings__Master="$IM_DB" dotnet run --project src/InstrumentManager.Master -- reproject --batch <batchId>
```

O `instrument.candidate` vai do Normalizer ao Master pela tabela `candidate_inbox` do PostgreSQL (padrão) ou pelo tópico `im.instrument.candidate.v1` do Kafka, então os dois rodam em processos separados (ADR "Candidate por inbox no PostgreSQL na Fase 0", em [`docs/spec/13-decisoes-adrs.md`](docs/spec/13-decisoes-adrs.md), e decisão 2 do [design da Fase 1](.kiro/specs/fase-1-confianca/design.md)). O transporte é `Normalizer:CandidateTransport` no Normalizer e `Master:CandidateTransport` no Master, os dois `Inbox` ou `Kafka` e iguais no mesmo ambiente; o compose usa `Kafka`. Pelo Kafka, o Master consome no grupo `im.master.candidate`, ignora `EventId` já aplicado e, depois das retentativas, desvia a mensagem que falha para `im.instrument.candidate.v1.dlq`. A conexão fica em `Normalizer:Kafka` e `Master:Kafka` (`BootstrapServers` e `SchemaRegistryUrl`). Com `Master:Kafka:Enabled`, a outbox do Master também publica no Kafka, em Avro. O Master marca cada item aplicado e apaga os já aplicados depois de `CandidateInboxDays` dias da `RetentionPolicy` do Registry (padrão do código 7; `0` guarda tudo). Para ler o candidate no mesmo processo, como alguns testes fazem, use `Normalizer:CandidateTransport=Memory`.

Mensagem que o consumidor não consegue processar, depois das retentativas, vai para `<tópico>.dlq` e não trava as seguintes. Corrigida a causa, o comando republica no tópico original o que ainda não voltou, com chave e cabeçalhos originais (rodar de novo não duplica):

```bash
docker compose exec master dotnet InstrumentManager.Master.dll dlq replay im.instrument.candidate.v1
```

Com `dotnet run`, o mesmo comando é `dotnet run --project src/InstrumentManager.Master -- dlq replay im.instrument.candidate.v1`, com `Master__Kafka__BootstrapServers`. As métricas `im.dlq.pending` e `im.dlq.oldest_age` (meter `InstrumentManager.Messaging`) dizem quanto há na DLQ à espera de replay e há quanto tempo.

Para o Landing ler payloads de arquivo, configure `Landing__InputDirectories__inoa` e/ou `Landing__InputDirectories__nelogica`. A chave legada `Landing__InputDirectory` continua apontando para a entrada do Inoa. Sem essas chaves ele só grava o que for publicado na inbox de `raw.received`.

Features planejadas seguem uma task de `.kiro/specs/<spec>/tasks.md` (`./scripts/task.sh <spec> <ID>`). O contexto para agentes está em `AGENTS.md`.
