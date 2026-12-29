# Instrument Manager

Base consolidada de instrumentos financeiros (renda variável, renda fixa e fundos). Cada fonte grava claims. O valor publicado é derivado por survivorship e pode ser recalculado. O `instrument_id` é um UUID v7 nosso; qualquer código externo resolve pela tabela de aliases.

Na Fase 0 o caminho é Inoa, Landing, Normalizer, Master e Query API, para ações, units, BDRs, FIIs, ETFs e CDB. O desenho completo está em [`docs/spec/`](docs/spec/) (índice em [`docs/README.md`](docs/README.md)).

![Fluxo de dados: das fontes ao consumidor, com a identidade resolvida](docs/diagrams/fluxo-de-dados.png)

O conector entrega o payload bruto. O Landing guarda o lote imutável. O Normalizer mapeia para claims e resolve o instrumento pelos aliases. O Master aplica a survivorship por campo e publica a mudança pela outbox. A Query API lê o modelo consolidado por `instrument_id` ou por alias. Preço, estratégia e prateleira entram depois, como faceta, e o Instrument Manager não chama o sistema de origem.

## Aplicações

São três aplicações para implantar. Os módulos continuam em projetos separados, com fronteiras e tabelas próprias, e rodam juntos no mesmo processo:

```mermaid
flowchart LR
  F["Fontes"] --> W
  subgraph W["worker"]
    direction LR
    L["Landing"] --> N["Normalizer"] --> M["Master"]
    E["Enrichment"]
  end
  subgraph A["api"]
    Q["Query API"]
    AD["Admin.Api"]
    QU["Quality"]
    P["Proveniência do Master"]
  end
  W <-->|"PostgreSQL e Kafka"| A
  A -->|"configuração do Registry"| W
  WEB["web: Admin.Web"] --> A
  C["Consumidores"] --> A
```

| Aplicação | Módulos | Para quê |
| --- | --- | --- |
| [`worker`](src/InstrumentManager.Worker/README.md) | Landing, Normalizer, Master e Enrichment | Processa o que as fontes mandam |
| [`api`](src/InstrumentManager.Api/README.md) | Query API, Admin.Api, Quality e a proveniência do Master | Atende consultas, curadoria e configuração |
| [`web`](src/InstrumentManager.Admin.Web/README.md) | Admin.Web | Interface no navegador |

Um módulo que precise escalar ou ser publicado sozinho volta a ter o próprio processo sem mudar o código dele ([como desmembrar](docs/spec/11-solucao-e-acesso.md#desmembrar-um-módulo)).

### Imagem e deploy

O [`Dockerfile`](Dockerfile) da raiz tem um target por aplicação:

```bash
docker build --target worker -t instrument-manager/worker .
```

O workflow [Deploy](.github/workflows/deploy.yml) (Actions, Run workflow) pede a aplicação (`worker`, `api`, `web` ou `todas`) e o ambiente. Ele publica a imagem no ECR com o commit como tag e troca a imagem do Deployment no EKS. As variáveis que cada ambiente do GitHub precisa ter estão no início do arquivo.

## Projetos

| Projeto | Papel |
| --- | --- |
| [InstrumentManager.Worker](src/InstrumentManager.Worker/README.md) | Aplicação `worker`: junta os módulos de processamento. |
| [InstrumentManager.Api](src/InstrumentManager.Api/README.md) | Aplicação `api`: junta os módulos com endpoints. |
| [InstrumentManager.Hosting](src/InstrumentManager.Hosting/README.md) | Configuração comum aos módulos e verificação de saúde. |
| [InstrumentManager.Contracts](src/InstrumentManager.Contracts/README.md) | Eventos e DTOs. É o que um consumidor referencia. |
| [InstrumentManager.Domain](src/InstrumentManager.Domain/README.md) | Modelo canônico, identidade e survivorship, sem I/O. |
| [InstrumentManager.Sources](src/InstrumentManager.Sources/README.md) | Adaptador por transporte e mapeador por formato. |
| [InstrumentManager.Messaging](src/InstrumentManager.Messaging/README.md) | Produtor e consumidor Kafka, retentativa e DLQ, compartilhados pelos hosts. |
| [InstrumentManager.Persistence](src/InstrumentManager.Persistence/README.md) | Executor das migrações dos hosts, com checksum no diário. |
| [InstrumentManager.Telemetry](src/InstrumentManager.Telemetry/README.md) | OpenTelemetry dos hosts e trace do lote do Landing à publicação. |
| [InstrumentManager.Landing](src/InstrumentManager.Landing/README.md) | Payload bruto imutável, para auditoria e replay. |
| [InstrumentManager.Normalizer](src/InstrumentManager.Normalizer/README.md) | Claims canônicos e resolução de identidade. |
| [InstrumentManager.Master](src/InstrumentManager.Master/README.md) | Claims, campo consolidado, histórico e outbox. |
| [InstrumentManager.Query.Api](src/InstrumentManager.Query.Api/README.md) | Consulta por `instrument_id` e por alias. |
| [InstrumentManager.Admin.Api](src/InstrumentManager.Admin.Api/README.md) | Registry da configuração, com aprovação por quatro olhos. |
| [InstrumentManager.Enrichment](src/InstrumentManager.Enrichment/README.md) | Esteira de enriquecimento: valida, decide pela política e aplica. |
| InstrumentManager.Sdk.Enrichers | Contratos para tipos de enriquecimento com regra própria. |
| InstrumentManager.Quality | Issues de curadoria, SLA, notificações e relatório Shadow. |
| [InstrumentManager.Admin.Web](src/InstrumentManager.Admin.Web/README.md) | Interface de consulta e curadoria (React e TypeScript). |

Testes: [Domain](tests/InstrumentManager.Domain.Tests/README.md), [Sources](tests/InstrumentManager.Sources.Tests/README.md) e [integração](tests/InstrumentManager.Integration.Tests/README.md).

```text
InstrumentManager.slnx
AGENTS.md
README.md
docs/spec/          desenho
docs/diagrams/      fluxo de dados
samples/            payloads do Inoa e da Nelogica, e a fonte fictícia do enriquecimento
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

O CI (`.github/workflows/ci.yml`) roda isso em todo PR e na `main`, e também falha por formatação. Warning é erro no build (`Directory.Build.props`). Para corrigir a formatação antes do push:

```bash
dotnet format InstrumentManager.slnx
```

O teste que cobre os critérios de saída da Fase 0 com os samples reais é o `PhaseZeroExitCriteriaTests`:

```bash
dotnet test tests/InstrumentManager.Integration.Tests --filter FullyQualifiedName~PhaseZeroExitCriteriaTests
```

### Subir tudo com docker compose

O `docker-compose.yml` sobe as três aplicações e o que elas usam. O Landing, dentro do `worker`, lê payloads do Inoa em `./data/inbox/inoa` e da Nelogica em `./data/inbox/nelogica`.

As dependências são o PostgreSQL, o Kafka (um broker em modo KRaft), o Confluent Schema Registry e o coletor OpenTelemetry. O serviço `kafka-init` cria os tópicos `im.*` e as respectivas `.dlq` com a retenção e a compactação da decisão 6 do [design da Fase 1](.kiro/specs/fase-1-confianca/design.md) ([`ops/kafka/create-topics.sh`](ops/kafka/create-topics.sh)) e termina. O `worker` e a `api` mandam traces e métricas por OTLP ao coletor, que entrega as métricas ao Prometheus e os traces ao Jaeger. O Grafana lê os dois e já sobe com os painéis (Fontes, Curadoria, Enriquecimento, Shadow, Kafka e DLQ) e as regras de alerta de [`ops/grafana/`](ops/grafana), na pasta *Instrument Manager*. Um lote vira um trace só, do `landing store` à publicação no Kafka; procure pelo serviço `worker` no Jaeger ou na fonte Jaeger do Grafana.

| Serviço | Endereço na máquina |
| --- | --- |
| `api` | `http://localhost:5181` |
| `web` | `http://localhost:5195` |
| `worker` | `http://localhost:5197` (só `/health` e `/health/live`) |
| PostgreSQL | `localhost:5433` |
| Kafka | `localhost:9092` (entre contêineres, `kafka:29092`) |
| Schema Registry | `http://localhost:8081` (compatibilidade padrão `BACKWARD`) |
| Coletor OTLP | `localhost:4317` (gRPC) e `localhost:4318` (HTTP) |
| Grafana | `http://localhost:3000` (leitura anônima; admin com a senha do `.env`) |
| Prometheus | `http://localhost:9090` |
| Jaeger | `http://localhost:16686` |

Quem tinha os contêineres antigos, um por módulo, sobe com `docker compose up -d --build --remove-orphans`. Os volumes não mudam.

As portas ficam só na interface local da máquina.

A senha do PostgreSQL não fica no repositório. Ela vem do `.env` na raiz, que o Git ignora. Crie uma vez, com um valor aleatório:

```bash
echo "POSTGRES_PASSWORD=$(openssl rand -hex 16)" > .env
```

A do admin do Grafana também. Quem já tem o `.env` acrescenta só esta linha:

```bash
echo "GRAFANA_ADMIN_PASSWORD=$(openssl rand -hex 16)" >> .env
```

O PostgreSQL fica exposto só em `localhost:5433`, com usuário `postgres`, a senha do `.env` e o banco `instrument_manager`. A senha vale a partir da primeira subida, quando o volume do banco é criado: se trocar o `.env` depois, zere o volume com `docker compose down -v`, que apaga também os payloads gravados. Um arquivo da pasta de entrada só é lido de novo se o conteúdo mudar.

### Mudou contrato ou tabela

Antes da produção, contrato Avro e tabela mudam no lugar, sem versão nova (ver "Antes da produção" no [`AGENTS.md`](AGENTS.md)). Quem já tem o ambiente criado precisa zerar os volumes quando aparecer um destes erros no log (`docker compose logs`):

- `O banco não corresponde ao schema do código`: o host não sobe.
- `O schema do subject '…' é incompatível com o registrado`: o host sobe, mas os eventos ficam na outbox.

```bash
docker compose down -v && docker compose up -d --build
```

O comando apaga banco, tópicos, schemas registrados, payloads brutos, métricas e o que foi feito pela Admin.Web (curadoria e configuração). Os arquivos em `data/inbox/` ficam no disco e entram de novo na subida.

### Roteiro da Fase 1

O roteiro roda do zero, nesta ordem, e cada passo usa o que o anterior deixou. Além do Docker, precisa de `curl` e `jq`. Zere o ambiente antes, para que os códigos CETIP do roteiro sejam novos. O `down -v` não limpa as pastas de entrada (`data/inbox/` é montada do disco): apague-as também, senão os arquivos de rodadas anteriores entram de novo na subida.

```bash
docker compose down -v && rm -rf data/inbox/inoa data/inbox/nelogica && docker compose up -d --build
```

Os comandos abaixo pegam tokens do emissor local (ambiente `Local`):

```bash
token() { curl -s -X POST "$1/local/token" -H "Content-Type: application/json" -d "{\"user\":\"$2\"}" | jq -r .access_token; }
TOKEN=$(token http://localhost:5181 reader)
```

Na Admin.Web (`http://localhost:5195`) o login local é um botão por usuário: `curator`, `approver`, `admin` ou `reader`. Num ambiente zerado, a fila de curadoria já abre com uma issue de frescor do `inoa` (`SourceFreshness`): o Quality a cria na subida, antes do primeiro lote. Só o responsável decide ou descarta: abra a issue, clique em Atribuir a mim e descarte-a.

#### 1. Cadastro pelo Inoa

```bash
mkdir -p data/inbox/inoa && cp samples/inoa/cdb-cdbr260086u.json samples/inoa/equities.json data/inbox/inoa/
```

Em poucos segundos o CDB e a ENBR3F estão na Query API:

```bash
curl -s -H "Authorization: Bearer $TOKEN" "http://localhost:5181/instruments/by-alias?idType=CETIP_CODE&idValue=CDBR260086U" | jq
```

Um lote vira um trace só, do `landing store` à publicação no Kafka: procure o serviço `worker` no Jaeger (`http://localhost:16686`).

#### 2. Curadoria: conflito, decisão na Web e Query API

O script cria um CDB novo com 110% do CDI pelo Inoa e 112% por uma fonte fictícia (`outro`). Ele fica Pending e abre issue. O código CETIP precisa ser novo a cada vez; o script para e religa o Master.

```bash
./scripts/cdb-conflict.sh CDB126TESTE1
```

1. Entre como `curator`. Na fila, abra `fixedIncome.indexPercent` do CDB126TESTE1, clique em Atribuir a mim, escolha `110` (inoa) e clique em Decidir.
2. Em poucos segundos o CDB sai de Pending na Query API, com `indexPercent` 110:

```bash
curl -s -H "Authorization: Bearer $TOKEN" "http://localhost:5181/instruments/by-alias?idType=CETIP_CODE&idValue=CDB126TESTE1" | jq '.instruments[0] | {isPending, indexPercent: .fields.fixedIncome.indexPercent}'
```

O conflito segura o grupo da taxa inteiro, mas só `fixedIncome.indexPercent`, o campo que diverge, abre issue. A decisão libera os outros campos do grupo junto.

#### 3. Shadow com a Nelogica

No ambiente `Local` o perfil da Nelogica é Shadow nas classes da fase e não cria instrumento. O fixture traz a ENBR3F com outro nome e sem CNPJ:

```bash
mkdir -p data/inbox/nelogica && cp tests/fixtures/nelogica/enbr3f.json data/inbox/nelogica/
```

1. Entre como `admin` (ou `approver`, ou `reader`), abra Fontes e escolha `nelogica`.
2. Em Relatório Shadow, `name` aparece com o valor Active (`ENERGIAS BR ON NM`), o que a Nelogica faria vencer (`ENERGIAS BR ON NM - Nelogica`) e o outcome `Overruled`. Os caminhos em que as duas fontes concordam (moeda, ISIN, ticker e status) entram com o outcome `Corroborated` e formam a cobertura. O CNPJ, que a Nelogica não traz, fica fora da cobertura.
3. A ENBR3F na Query API não muda: claims Shadow não vão ao read model nem aos eventos do instrumento.

O painel Shadow do Grafana mostra as mesmas divergências e a cobertura por fonte.

#### 4. Alertas: notificação na Web e regra no Grafana

O SLA padrão de issue crítica avisa em 2 h. Para ver o escalonamento em minutos, proponha um SLA curto (aviso em 1 min, responsável em 2 min, alerta em 3 min):

```bash
./scripts/registry-propose.sh CurationSla default "Prazos curtos para ver o escalonamento no ambiente local." <<'JSON'
{ "rules": [ { "criticality": "Critical", "kinds": [], "steps": [
  { "stage": "Warning", "after": "00:01:00", "recipients": ["curator"] },
  { "stage": "Owner", "after": "00:02:00", "recipients": ["curator", "approver"] },
  { "stage": "Alert", "after": "00:03:00", "recipients": ["curator", "approver"] } ] } ] }
JSON
```

1. Entre como `approver`. Em Aprovações, aprove o SLA de curadoria.
2. Crie outro conflito e deixe a issue aberta:

```bash
./scripts/cdb-conflict.sh CDB126TESTE2
```

3. O Quality avalia o SLA a cada minuto. Depois de 1 a 2 minutos, entre como `curator`: o sino do cabeçalho mostra a notificação "Conflito em fixedIncome.indexPercent de CDB126TESTE2: prazo de aviso do SLA atingido.", e depois as das etapas de responsável e de alerta.
4. Uns 5 minutos depois do conflito, a regra "Issue na etapa de alerta do SLA" dispara no Grafana (`http://localhost:3000`, Alerting, Alert rules, pasta Instrument Manager). O painel Curadoria mostra as issues por etapa.

Não decida a issue do CDB126TESTE2: o passo seguinte a resolve pela política.

#### 5. Mudança de política com aprovação

A política de campo não tem edição na Web nesta fase; a proposta vai pela Admin.Api e a aprovação pela Web. Esta proposta rebaixa `fixedIncome.indexPercent` para Normal e põe a fonte `outro` na frente do Inoa:

```bash
jq '.sourceOrder = ["outro", "inoa"]
  | (.classes[] | select(.name == "FixedIncome") | .fields[] | select(.path == "fixedIncome.indexPercent") | .criticality) = "Normal"
  | {document: .}' src/InstrumentManager.Contracts/Policy/field-policy.v1.json \
  | ./scripts/registry-propose.sh FieldPolicySet default "Taxa do CDB passa a Normal, com a fonte outro na frente."
```

1. Entre como `approver`. Em Aprovações, aprove a política de campo.
2. O Master recebe o `policy.changed` e recalcula, a partir dos claims gravados, os instrumentos das classes afetadas. Em poucos segundos o CDB126TESTE2 sai de Pending com `indexPercent` 112, da fonte `outro`. O CDB126TESTE1 fica com 110 (a decisão da curadoria vence) e o CDBR260086U, que só tem o Inoa, não muda:

```bash
for code in CDB126TESTE1 CDB126TESTE2 CDBR260086U; do
  curl -s -H "Authorization: Bearer $TOKEN" "http://localhost:5181/instruments/by-alias?idType=CETIP_CODE&idValue=$code" \
    | jq -c --arg code "$code" '.instruments[0] | {code: $code, isPending, indexPercent: .fields.fixedIncome.indexPercent}'
done
```

O log do Master registra `Field policy version 2 recalculated: 1 instruments published changes in this run.` A issue do CDB126TESTE2 continua aberta no Quality: o recálculo não fecha issue. Atribua-a a você e descarte-a.

#### 6. Bootstrap pelo tópico de estado (`publish-state`)

O `im.instrument.state.v1` é compactado e traz o registro completo de cada instrumento publicado: um consumidor novo lê o tópico desde o começo. Para reconstruí-lo depois de perdê-lo, apague o tópico, recrie-o e rode o `publish-state`:

```bash
docker compose exec kafka /opt/kafka/bin/kafka-topics.sh --bootstrap-server localhost:29092 --delete --topic im.instrument.state.v1
docker compose run --rm kafka-init
docker compose exec worker dotnet InstrumentManager.Worker.dll publish-state
```

O comando responde `4 state(s) gravado(s) na outbox. Instrumentos publicados: 4.` (os três CDBs e a ENBR3F). A outbox do Master publica no tópico, e as chaves (os `instrument_id`) aparecem com:

```bash
docker compose exec kafka /opt/kafka/bin/kafka-console-consumer.sh --bootstrap-server localhost:29092 \
  --topic im.instrument.state.v1 --from-beginning --property print.key=true --property print.value=false --timeout-ms 10000
```

O consumidor sai com `TimeoutException` depois de 10 s sem mensagem nova, o que é esperado; a última linha diz quantas leu (`Processed a total of 4 messages`). O valor é Avro, com o schema no Schema Registry. A `version` de cada instrumento não muda, e rodar o comando de novo não grava nada (`0 state(s)`): o `EventId` vem de `InstrumentId` + `version`.

### Roteiro da Fase 2.1: enriquecimento

Uma fonte e um tipo inventados ([`samples/synthetic/`](samples/synthetic)) passam pela esteira só com configuração no Registry. Rode do zero, com os comandos do início do roteiro da Fase 1 (`down -v`, `up` e as funções de token). Cada passo usa o que o anterior deixou.

#### 1. Cadastro, tipo e fonte

```bash
mkdir -p data/inbox/inoa && cp samples/inoa/equities.json data/inbox/inoa/
```

```bash
./scripts/registry-propose.sh EnrichmentType analystNote "Nota de analista." < samples/synthetic/analyst-note.type.json
```

```bash
./scripts/registry-propose.sh SourceProfile partner-demo "Parceiro fictício." < samples/synthetic/partner-demo.profile.json
```

Entre na Admin.Web como `approver` e aprove as duas em Aprovações. As telas Enriquecimentos (Novo tipo) e Fontes (Nova fonte) fazem as mesmas propostas, como `admin`.

#### 2. Item que espera aprovação

O script publica no tópico genérico `im.enrichment.inbound.v1`, como faria qualquer fonte. O segundo item não segue o schema do tipo:

```bash
./scripts/enrichment-send.sh samples/synthetic/note-invalid.json samples/synthetic/note-buy.json
```

Entre como `curator`. O inválido foi recusado sozinho (`docker compose logs worker` mostra `Rejected`) e não travou o outro, que está na fila como Enriquecimento em aprovação. Abra-o, confira o conteúdo, clique em Atribuir a mim e aprove. A nota aparece na Query API:

```bash
curl -s -H "Authorization: Bearer $TOKEN" "http://localhost:5181/instruments/by-alias?idType=TICKER&idValue=ENBR3F&include=analystNote" | jq '.instruments[0].enrichments'
```

#### 3. Troca para aprovação automática

```bash
./scripts/registry-propose.sh EnrichmentPolicy analystNote "Parceiro conferido." < samples/synthetic/analyst-note.policy-automatic.json
```

Aprove como `approver` e mande a nota seguinte:

```bash
./scripts/enrichment-send.sh samples/synthetic/note-hold.json
```

Ela é aplicada direto, sem issue: a consulta do passo 2 passa a responder `Hold`, na versão 2.

#### 4. Referência pendente que se resolve sozinha

Esta nota cita um CDB que ainda não está no cadastro. Ela espera, sem criar instrumento:

```bash
./scripts/enrichment-send.sh samples/synthetic/note-cdb.json
```

Quando o CDB entra pelo Inoa, ela segue sozinha em poucos segundos:

```bash
cp samples/inoa/cdb-cdbr260086u.json data/inbox/inoa/
```

```bash
curl -s -H "Authorization: Bearer $TOKEN" "http://localhost:5181/instruments/by-alias?idType=CETIP_CODE&idValue=CDBR260086U&include=analystNote" | jq '.instruments[0].enrichments'
```

O painel Enriquecimento do Grafana mostra os itens por resultado, a idade da fila de aprovação e a das referências pendentes. Os alertas disparam com 1 dia de fila e 3 dias de pendência. No Jaeger, o trace do item vai do `landing store` à publicação no `im.enrichment.events.v1`; a aprovação e a resolução da pendência continuam o mesmo trace.

### Roteiro da Fase 2.4: renda fixa de balcão e Tesouro

Usa as amostras de certificação do Inoa ([`samples/inoa/2026-12-24/`](samples/inoa/2026-12-24)). Quem tem um ambiente anterior a esta fase precisa rodar do zero, com os comandos do início do roteiro da Fase 1 (`down -v`, `up` e as funções de token): as classes novas mudam a tabela de instrumentos e a configuração inicial do Registry.

#### 1. Carga

```bash
mkdir -p data/inbox/inoa && cp samples/inoa/2026-12-24/debts.json data/inbox/inoa/
```

O arquivo tem 18 linhas. Em poucos segundos, 11 viram títulos de renda fixa, cada um na sua classe. As 2 linhas do IDKAETF11 viram um ETF só, porque têm o mesmo código CETIP, e só a linha vigente alimenta o cadastro. As 5 linhas `AGXY-*`, da B3, são recusadas:

```bash
curl -s -H "Authorization: Bearer $TOKEN" "http://localhost:5181/instruments?limit=100" | jq -r '.items[] | [.kind, .indexer // "-", .maturityDate // "-", (.aliases[] | select(.idType == "TICKER") | .idValue)] | @tsv' | sort
```

O resumo do lote mostra a contagem e o motivo do que não saiu (12 candidates, 5 `Unmapped` e 1 `SupersededLine`, a linha antiga do ETF):

```bash
docker compose exec -T postgres psql -U postgres -d instrument_manager -Atc "SELECT payload FROM normalizer_outbox WHERE type = 'ingest.batch-normalized' AND correlation_id LIKE '%debts.json'" | jq '{Candidates, Skipped}'
```

#### 2. Mesmo código SELIC, vencimentos diferentes

As duas NTN-B têm o código 760199 e são dois instrumentos. O código leva o vencimento:

```bash
for maturity in 20261201 20261203; do
  curl -s -H "Authorization: Bearer $TOKEN" "http://localhost:5181/instruments/by-alias?idType=SELIC_CODE&idValue=760199@$maturity" \
    | jq -c '.instruments[0] | {instrumentId, kind, type: .fields.fixedIncome.type, maturityDate: .fields.fixedIncome.maturityDate}'
done
```

#### 3. Filtro por classe e taxa

A ADAG12 e a BNWT81 são prefixadas: `indexer` PRE, sem percentual do índice.

```bash
curl -s -H "Authorization: Bearer $TOKEN" "http://localhost:5181/instruments?kind=Debenture" | jq -r '.items[].href' | while read -r href; do
  curl -s -H "Authorization: Bearer $TOKEN" "http://localhost:5181$href" | jq -c '.fields.fixedIncome | {indexer, indexPercent, fixedRate, accrual}'
done
```

### Mudar o modo de uma fonte pela Admin.Web

1. Entre como `admin`, abra Fontes, escolha a fonte e clique em Propor mudança. Ajuste os alvos e o modo, informe o motivo e envie para aprovação.
2. Saia e entre como `approver`. Em Aprovações, compare a proposta com o perfil vigente e aprove, ou rejeite com motivo.
3. A versão aprovada aparece como vigente na página da fonte e em `GET /registry/items/SourceProfile/<fonte>/active` da Admin.Api.

O Normalizer aplica o modo novo em poucos segundos, aos arquivos que chegarem depois. Com o Inoa em `Off`, por exemplo, um CDB novo não entra no cadastro. O que já foi ingerido não muda.

### Subir com dotnet run

A `api` e o `worker` usam a mesma connection string (`ConnectionStrings__InstrumentManager`) e cada módulo cria as próprias tabelas ao iniciar. O `worker` lê a configuração do Registry na `api`, em `http://localhost:5181`; enquanto ela não responde, valem os padrões do código. Se o compose estiver no ar, pare antes os serviços `api` e `worker`, que usam as mesmas portas.

```bash
docker run -d --name im-postgres -e POSTGRES_PASSWORD=postgres -e POSTGRES_DB=instrument_manager -p 5432:5432 postgres:16-alpine
```

```bash
export IM_DB="Host=localhost;Port=5432;Database=instrument_manager;Username=postgres;Password=postgres"
```

```bash
ConnectionStrings__InstrumentManager="$IM_DB" dotnet run --project src/InstrumentManager.Api
```

```bash
ConnectionStrings__InstrumentManager="$IM_DB" dotnet run --project src/InstrumentManager.Worker
```

Um módulo ainda sobe sozinho pelo próprio projeto, para depurar (`dotnet run --project src/InstrumentManager.Normalizer`), com a connection string e a seção dele (`ConnectionStrings__Normalizer`, `Normalizer__Kafka__...`).

A `api` fica em `http://localhost:5181`, por exemplo `GET /instruments/by-alias?idType=TICKER&idValue=ENBR3F`. Todos os endpoints dela exigem JWT, menos os de saúde. No ambiente `Local` (launch profile `http` e compose), `POST /local/token` com `{ "user": "reader" | "curator" | "approver" | "admin" }` devolve o Bearer. Também no `Local`, ela publica o contrato OpenAPI em `GET /openapi/v1.json` e as interfaces Scalar em `/scalar` e Swagger UI em `/swagger` (por exemplo `http://localhost:5181/scalar`), sem exigir token; para chamar os endpoints por elas, cole o `access_token` no campo do Bearer. `ApiDocs:Interface` (`ApiDocs__Interface` no compose) escolhe quais sobem: `Both` (padrão), `Scalar`, `Swagger` ou `None`. Nos demais endpoints, sem credencial a resposta é `401`; papel insuficiente ou audiência `partner:…` é `403`. Em dev, stag e prod o emissor é o Amazon Cognito (`Authentication:Authority` e `Authentication:Audience`); o token precisa da claim `audience` (`internal` ou `partner:<id>`) e dos papéis como grupos. O payload bruto vai para `data/raw`, dentro do projeto do `worker` (`Shared:StoragePath`). Para gravar no S3, use `Shared__RawStorage=S3` e `Shared__S3__Bucket=<bucket>`; as credenciais vêm da cadeia padrão do SDK da AWS ([chaves e permissões](docs/spec/10-infra-e-configuracao.md#onde-o-payload-fica)).

Para recalcular o consolidado a partir de um lote do Landing:

```bash
ConnectionStrings__InstrumentManager="$IM_DB" dotnet run --project src/InstrumentManager.Worker -- reproject --batch <batchId>
```

O `instrument.candidate` vai do Normalizer ao Master pela tabela `candidate_inbox` do PostgreSQL (padrão) ou pelo tópico `im.instrument.candidate.v1` do Kafka, então os dois podem voltar a rodar em processos separados (ADR "Candidate por inbox no PostgreSQL na Fase 0", em [`docs/spec/13-decisoes-adrs.md`](docs/spec/13-decisoes-adrs.md), e decisão 2 do [design da Fase 1](.kiro/specs/fase-1-confianca/design.md)). O transporte é `Shared:CandidateTransport` (`Inbox` ou `Kafka`); o compose usa `Kafka`. Pelo Kafka, o Master consome no grupo `im.master.candidate`, ignora `EventId` já aplicado e, depois das retentativas, desvia a mensagem que falha para `im.instrument.candidate.v1.dlq`. A conexão fica em `Shared:Kafka` (`BootstrapServers` e `SchemaRegistryUrl`). Com `Shared:Kafka:Enabled`, as outboxes também publicam no Kafka, em Avro. O Master marca cada item aplicado e apaga os já aplicados depois de `CandidateInboxDays` dias da `RetentionPolicy` do Registry (padrão do código 7; `0` guarda tudo). Para ler o candidate no mesmo processo, como alguns testes fazem, use `Normalizer:CandidateTransport=Memory`.

Mensagem que o consumidor não consegue processar, depois das retentativas, vai para `<tópico>.dlq` e não trava as seguintes. Corrigida a causa, o comando republica no tópico original o que ainda não voltou, com chave e cabeçalhos originais (rodar de novo não duplica):

```bash
docker compose exec worker dotnet InstrumentManager.Worker.dll dlq replay im.instrument.candidate.v1
```

Com `dotnet run`, o mesmo comando é `dotnet run --project src/InstrumentManager.Worker -- dlq replay im.instrument.candidate.v1`, com `Shared__Kafka__BootstrapServers`. As métricas `im.dlq.pending` e `im.dlq.oldest_age` (meter `InstrumentManager.Messaging`) dizem quanto há na DLQ à espera de replay e há quanto tempo.

O lote bruto que o Normalizer não consegue processar segue a mesma ideia: repete com espera crescente e, depois de 5 tentativas, vai para quarentena sem travar os outros. Corrigida a causa, `docker compose exec worker dotnet InstrumentManager.Worker.dll retry --batch <id>` o devolve à fila ([detalhes](src/InstrumentManager.Normalizer/README.md#lote-que-falha)).

Para o Landing ler payloads de arquivo, configure a pasta e o formato de cada fonte: `Landing__Sources__inoa__Directory` e `Landing__Sources__inoa__Format=inoa.json`, ou `Landing__Sources__nelogica__Directory` e `Landing__Sources__nelogica__Format=nelogica.instrument.v1`. Entrada incompleta ou formato sem mapeador impede a subida. Sem nenhuma fonte, ele só grava o que for publicado na inbox de `raw.received`.

Features planejadas seguem uma task de `.kiro/specs/<spec>/tasks.md` (`./scripts/task.sh <spec> <ID>`). O contexto para agentes está em `AGENTS.md`.
