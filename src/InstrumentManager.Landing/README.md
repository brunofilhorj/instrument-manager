# InstrumentManager.Landing

Módulo da aplicação [`worker`](../InstrumentManager.Worker/README.md). As chaves `Landing:*` abaixo valem com o módulo sozinho; na aplicação, as comuns vêm de `Shared:*`.

Worker que guarda o payload bruto, imutável, com hash, fonte e horário. O reprocessamento parte daqui quando um mapeamento muda, sem voltar ao fornecedor.

Consome `raw.received` e publica `raw.stored` (URI do objeto, hash, tamanho e formato). A retenção é por fonte, pela `RetentionPolicy` do Registry (seção `Landing:Registry`; sem `BaseAddress` valem 24 meses com mudança cadastral e 30 dias sem). Fonte sem entrada própria usa `DefaultRetention`.

O payload vai para o disco (`Landing:StoragePath`, padrão) ou para o S3 (`Landing:RawStorage=S3` e `Landing:S3:Bucket`). Normalizer e Master leem do mesmo lugar; no `worker`, a configuração é uma só (`Shared:RawStorage`, `Shared:S3:Bucket`) ([detalhes](../../docs/spec/10-infra-e-configuracao.md#onde-o-payload-fica)).

Cada fonte por arquivo é uma entrada em `Landing:Sources:<sourceId>`, com `Directory` e `Format`. O Landing varre as pastas a cada 2 segundos e não sobe com entrada incompleta ou formato sem mapeador.

Enriquecimento de qualquer fonte chega pelo tópico `im.enrichment.inbound.v1`, ligado com `Landing:Kafka:BootstrapServers` (e `SchemaRegistryUrl`). Cada mensagem vira um lote no formato `enrichment.v1+json`, e o offset só é confirmado com o lote gravado. Se a gravação falhar em todas as tentativas, a mensagem vai para a `.dlq`.

## Quando usar

Como primeiro durável depois do conector. O adaptador só confirma a mensagem quando `PublishAsync` deste fluxo conclui.

## Quando não usar

Não mapeie o formato do fornecedor e não resolva instrumento. Um lote grande demais para o evento usa claim check: o objeto fica aqui e o evento leva a URI.

## Componentes

O host sobe um `BackgroundService`. O componente de domínio deste serviço é o lote armazenado a partir de `RawEnvelope` (o tipo vive em `InstrumentManager.Sources`).

```csharp
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
```

```csharp
public sealed record StoredRaw(
    string SourceId,
    string BatchId,
    string Format,
    string ObjectUri,
    string Hash,
    long Size,
    DateTimeOffset ReceivedAt);
```

`BatchId` é o hash do payload mais o offset externo, para a entrega ao menos uma vez ser idempotente. O desenho do serviço está em [`docs/spec/01-servicos.md`](../../docs/spec/01-servicos.md) e o do evento em [`docs/spec/09-eventos.md`](../../docs/spec/09-eventos.md).
