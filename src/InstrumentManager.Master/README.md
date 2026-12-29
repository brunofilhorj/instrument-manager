# InstrumentManager.Master

Módulo da aplicação [`worker`](../InstrumentManager.Worker/README.md). A leitura de proveniência roda na [`api`](../InstrumentManager.Api/README.md). As chaves `Master:*` abaixo valem com o módulo sozinho; na aplicação, as comuns vêm de `Shared:*`.

Worker da fonte da verdade. Grava claims, aplica a survivorship por campo, guarda o histórico nos dois relógios e publica `instrument.created`, `instrument.updated` e `instrument.status-changed` pela outbox. A cada versão publicada grava também o `instrument.state` (registro completo lido da projeção de leitura, para o tópico compactado `im.instrument.state.v1`); instrumento Pending não emite state. Claims Shadow são comparadas sem mudar o cadastro e podem publicar `dq.shadow-divergence-detected` em `im.dq.v1`.

Consome `instrument.candidate` da `candidate_inbox` ou do Kafka (`Master:CandidateTransport`), idempotente por `EventId`, e publica a outbox no Kafka em Avro com `Master:Kafka:Enabled`. Com o Kafka ligado, consome também `dq.resolved` de campo: grava o claim da curadoria e, se o instrumento estava Pending, publica `instrument.created` e `instrument.state`. Um job devolve ao cálculo o override cuja validade venceu. O engine é `ISurvivorshipEngine`, em `InstrumentManager.Domain`, chamado dentro da transação que também grava a outbox. PostgreSQL é o banco. O desenho está em [`docs/spec/04-survivorship.md`](../../docs/spec/04-survivorship.md).

## Quando usar

Para persistir o valor consolidado e emitir o fato que Query API, preço e facetas consomem. Reprocessar a partir do Landing recalcula por aqui, porque a decisão é determinística.

## Quando não usar

Não leia o payload do fornecedor e não sirva a consulta do cadastro. A Query API tem modelo de leitura próprio; aqui só há a leitura da proveniência. Campo que muda todo dia fica fora do hash cadastral.

## Componentes

```csharp
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
```

```csharp
var result = engine.Resolve(new ResolveInput(
    instrumentId, path, claims, current, policy, asOf));

await store.SaveAsync(result, cancellationToken);

if (result.Next is not null && result.Outcome is not ResolutionOutcome.Held and not ResolutionOutcome.Pending)
{
    await outbox.EnqueueAsync(
        new InstrumentUpdated(instrumentId, version, recordedAt, changes),
        cancellationToken);
}
```

`ValidFrom`/`ValidTo` dizem quando o valor vale no mercado. `RecordedAt` diz quando o sistema soube. `Held` e `Pending` não entram no evento de atualização do valor publicado.

## Configuração do Registry

A política de campo (`FieldPolicySet`) e a retenção (`RetentionPolicy`) vêm do Registry pelo `InstrumentManager.Registry.Client` (decisão 11 do [design da Fase 1](../../.kiro/specs/fase-1-confianca/design.md)). A seção é `Master:Registry`: `BaseAddress` (o Admin.Api) e `LocalCopyDirectory` (cópia da última versão carregada); opcionais `RequestTimeout`, `RetryInterval` e `ConsumerGroupPrefix`. Sem `BaseAddress`, o Registry fica desligado e valem os padrões do código, os mesmos da Fase 0: a semente `field-policy.v1.json` e a inbox de 7 dias. Com o Kafka em uso no host (`Master:Kafka:Enabled` ou `Master:CandidateTransport=Kafka`), as versões novas chegam pelo `im.admin.v1`; sem ele, o host fica com o que carregou na subida.

O `CandidateApplier` lê a política uma vez por candidate, a limpeza da `candidate_inbox` lê `RetentionPolicy.CandidateInboxDays` a cada rodada e a da `outbox` publicada lê `RetentionPolicy.OutboxDays` (zero guarda tudo). O `reproject` faz a mesma cascata numa carga só e informa a origem e a versão da política usada.

Uma versão nova da política de campo recalcula o cadastro a partir dos claims gravados (`FieldPolicyRecalculationWorker`, acordado pelo gancho do Registry.Client): só as classes e caminhos que a versão mudou, em lotes retomáveis pela tabela `field_policy_recalculation`, e só campo com resultado diferente publica evento. O desenho está em [`docs/spec/10-infra-e-configuracao.md`](../../docs/spec/10-infra-e-configuracao.md) (Recálculo por mudança de política).

## Shadow

Cada claim persiste seu `mode` (`Active` por padrão ou `Shadow`). O Master resolve e projeta apenas claims Active; para um novo claim Shadow, compara o resultado Active com o resultado incluindo Shadow, grava divergências em `shadow_divergence` e publica o evento DQ pela mesma outbox. Caminhos Active ausentes na fonte Shadow são medidos como falta de cobertura, não como divergência. Claims Shadow históricos não são promovidos quando um alvo passa a Active: somente claims recebidos depois da ativação concorrem.

## Modelo de leitura

Na mesma transação do outbox, o `InstrumentReadProjector` refaz a projeção do instrumento em `instrument_read` (kind, status, version e campos em Held), `instrument_read_field` (cópia do histórico de `resolved_field`) e `instrument_read_alias` (cópia de `instrument_aliases`). A Query API lê só essas tabelas. A projeção só é refeita quando um candidate grava claim Active ou muda campo; claims Shadow não a alteram. Um alias novo sem claim novo aparece na próxima aplicação.

## Proveniência por HTTP

`GET /instruments/{id}/provenance` devolve o papel e os outros instrumentos dele, os identificadores com vigência, a linha vigente por fonte e, por campo, o histórico resolvido e os claims (`claimCount` diz o total; vêm os 20 mais recentes e os que venceram). É o que a tela de instrumento da Admin.Web usa. Exige JWT de audiência `internal` com qualquer papel; claims Shadow só para `curator`, `approver` e `admin`. A configuração é `Authentication`, como nas outras APIs. No `dotnet run` a porta é a 5199, no ambiente `Local`.

## Schema na subida

O Master aplica só o próprio schema de escrita. Identidade e `candidate_inbox` são do Normalizer: o Master espera `schema_migrations` e `normalizer_schema_migrations` chegarem à versão que o código exige e então cria `master_schema_migrations`. Sem o Normalizer no ar, o worker não começa. Se um desses diários foi criado por outra versão do SQL, o Master falha na subida em vez de esperar. O `reproject` exige os mesmos diários já migrados.

## Republicar o state (`publish-state`)

```bash
dotnet run --project src/InstrumentManager.Worker -- publish-state
```

Lê o modelo de leitura e grava na outbox um `instrument.state` por instrumento publicado; instrumento Pending fica de fora. Não cria versão nem mexe em `resolved_field`: a `version` do state é a que já está em `instrument_read`. O `EventId` é um UUID v5 de `InstrumentId` + `version` (`StateEventId`), então rodar outra vez sem versão nova não grava linha nova (`ON CONFLICT DO NOTHING`). O `OutboxWorker` publica no tópico compactado `im.instrument.state.v1`.

Use para preencher o tópico de state de instrumentos publicados antes dele existir ou para reconstruí-lo depois de perder o tópico. Configuração: `ConnectionStrings:InstrumentManager`. Os outros comandos do host são `reproject` (recalcula a partir do Landing) e `dlq replay` (reprocessa a DLQ); `<comando> --help` descreve cada um.

O `Worker` de hoje é o template do Worker Service e ainda não abre transação nem outbox.

## Reprojetar lotes do Landing (`reproject`)

```bash
dotnet run --project src/InstrumentManager.Worker -- reproject --source nelogica
dotnet run --project src/InstrumentManager.Worker -- reproject --source inoa --since 2026-12-01
```

Reprocessa os lotes imutáveis pelo perfil da fonte vigente no Registry (ou pela cópia local/padrão do código).
`--since` é opcional, inclusivo e usa a data UTC de `recorded_at` do lote. O mapper recebe a data original do lote,
e claims fora dos alvos Active ou Shadow atuais continuam descartados; o replay não altera o payload do Landing.

O instrumento sai da mesma cascata da ingestão (`docs/spec/03-identidade.md`). Item em conflito, à espera do instrumento
ou sem dado obrigatório não é aplicado nem interrompe os demais: o comando mostra quantos ficaram de fora.
