# Contrato .NET

## Fontes: um contrato, vários transportes

Kafka, RabbitMQ, SQS, REST, arquivo e banco implementam a mesma interface. O adaptador só entrega o payload bruto; quem entende o formato é o mapeador.

```
public interface IInstrumentSource
{
    string SourceId { get; }
    SourceCapabilities Capabilities { get; }   // Push, Pull, Snapshot, Delta, Backfill
    Task StartAsync(ISourceContext ctx, CancellationToken ct);
    Task StopAsync(CancellationToken ct);
    Task<SourceHealth> CheckHealthAsync(CancellationToken ct);
}

public interface ISourceContext
{
    // Conclui só depois de gravar no Landing. O adaptador confirma (ack) a mensagem depois disso.
    ValueTask PublishAsync(RawEnvelope envelope, CancellationToken ct);
    ICheckpointStore Checkpoints { get; }
}

public sealed record RawEnvelope(
    string SourceId, string BatchId, string Format,
    ReadOnlyMemory<byte> Payload, DateTimeOffset ReceivedAt,
    string? ExternalOffset, IReadOnlyDictionary<string, string> Headers);
```

## Mapeador: payload bruto vira claims

Função pura e testável com arquivos de exemplo. Mapeamentos simples podem ser declarativos (JSON/YAML); os complexos são classes C#.

```
public interface IInstrumentMapper
{
    string Format { get; }   // ex.: fornecedor-a.csv.v2
    IEnumerable<MappingResult> Map(RawEnvelope raw, DateOnly today);
}

public sealed record MappingResult   // claim set, item de enriquecimento ou descarte com motivo: sempre um só
{
    public InstrumentClaimSet? ClaimSet { get; }
    public EnrichmentSubmission? Enrichment { get; }
    public MappingDiscard? Discard { get; }   // Unmapped | OutOfScope | Quarantined
    public string? Reason { get; }
}

public interface ICadastralFingerprint   // opcional, no mapeador
{
    string? CadastralHash(ReadOnlyMemory<byte> payload);
}

public sealed record InstrumentClaimSet(
    InstrumentKind Kind, IReadOnlyList<IdentifierRef> Identifiers,
    IReadOnlyList<Claim> Claims, DateTimeOffset ObservedAt,
    NormalizedIssuer? Issuer = null);

public sealed record Claim(string Path, JsonElement Value, DateTimeOffset? ValidFrom, double? Confidence);
```

- **Escolha pelo formato.** O `MapperRegistry` indexa os mapeadores por `Format` e serve ao Landing, ao Normalizer e ao `reproject`. Ele descobre os mapeadores do assembly `InstrumentManager.Sources`, então fonte nova só mexe na própria pasta. Formato repetido falha na subida; formato sem mapeador falha o lote.
- **Arquivo por configuração.** Um `FileInstrumentSource` só atende todas as fontes por arquivo, com `Landing:Sources:<sourceId>` (`Directory` e `Format`). Entrada incompleta ou formato sem mapeador impede a subida do Landing.
- **Nome de fonte fora do lugar falha o teste.** O `SourceNameArchitectureTests` procura os nomes das pastas de mapeador em todo o `src/`, inclusive em comentários, fora da pasta da fonte, da semente do Registry e da configuração.
- **Sem relógio.** Quem chama informa o "hoje": o Normalizer passa a data corrente (UTC) e o `reproject`, a data do lote.
- **Um resultado por item.** Item com dado inválido vira descarte com motivo. Só payload ilegível lança exceção.
- **Hash cadastral opcional.** Mapeador que implementa `ICadastralFingerprint` dá ao Landing o hash sem os campos que mudam todo dia. Sem ele, o lote fica sem hash cadastral.

## Enriquecimento

Contrato único da esteira (Fase 2.1). Serve a qualquer tipo e não cita o produtor.

```
public sealed record EnrichmentSubmission(
    string SourceId, string Type, int SchemaVersion, string ItemKey,
    EnrichmentOperation Operation,                    // Upsert | Close
    IReadOnlyList<EnrichmentReference> References,
    DateTimeOffset ObservedAt, JsonElement Payload);

public sealed record EnrichmentReference(
    string RefId, IReadOnlyList<EnrichmentIdentifier> Identifiers, bool Required);

public sealed record EnrichmentIdentifier(string Type, string Value, string? Venue = null);

public interface IEnrichmentHandler
{
    string Type { get; }
    ValidationResult Validate(EnrichmentItem item, EnrichmentContext context);   // pura
    Task ApplyAsync(EnrichmentItem item, IEnrichmentTransaction tx, CancellationToken ct);
}
```

Decidido na implementação (T-05 da Fase 2.1):

- **O produtor só depende de `Contracts`.** Por isso a referência leva `EnrichmentIdentifier`, com o tipo pelo nome (`TICKER`, `ISIN`…), e não o `IdentifierRef` de `Sources`.
- **Formato canônico `enrichment.v1+json`.** Um objeto `EnrichmentSubmission` ou uma lista deles, em *camelCase*. Todos os campos são obrigatórios; `references` pode ser vazia, e `payload` só pode ser `null` em `Close`.
- **Item inválido recusa só o item**, com motivo: campo ausente, tipo de identificador desconhecido, `refId` repetido, `observedAt` sem fuso ou `sourceId` diferente da fonte do lote.
- **Identificador normalizado na entrada** (T-07): ISIN e CNPJ com dígito verificador conferido, ticker em maiúsculas. ISIN ou CNPJ inválido recusa o item.
- **O mapeador não valida o conteúdo.** Isso é do schema registrado para o tipo, na esteira.

Decidido na implementação do host (T-09 da Fase 2.1), para conteúdo repetido em `State` e `Links`:

- **O conteúdo inclui os instrumentos.** O mesmo payload com outro instrumento resolvido é conteúdo novo.
- **A fonte voltou atrás.** Se ela reenvia o conteúdo aplicado enquanto outro espera aprovação, o que esperava é substituído. Entrega atrasada não conta.
- **Recusa automática é reavaliada** a cada envio, porque o schema ou a política pode ter mudado. O mesmo resultado não gera outro evento. Só a recusa de um curador vale para os próximos envios.

Extensões opcionais do handler, para qualquer tipo:

- **`ISeriesHandler`** (Fase 2.1): diz quais observações equivalem a uma recusada e por quanto tempo. Na Fase 2.2 o prazo passa a depender do item.
- **`IStatefulHandler`** (Fase 2.2): carrega, sob trava por instrumento, o que a validação precisa comparar. `Validate` continua pura e recebe o resultado no contexto, junto com a classe e a moeda dos instrumentos.

## Enriquecedor calculado e registro

O `IFacetEnricher` (Fase 3.5) calcula uma análise a partir de outros dados e entrega o resultado pela mesma esteira.

```
public interface IFacetEnricher
{
    string Facet { get; }
    int Version { get; }
    IReadOnlyCollection<string> DependsOn { get; }   // forma o DAG de enriquecimento
    Task<FacetResult?> EnrichAsync(EnrichmentContext ctx, CancellationToken ct);
}

services.AddInstrumentSources(s => s
    .AddKafka("enriquecimento", o => o.Topic = "im.enrichment.inbound.v1")
    .AddRestPolling("fornecedor-a", o => o.Interval = TimeSpan.FromMinutes(15))
    .AddFileDrop("escritorio-b", o => o.Path = "sftp://parceiros/b")
    .AddDbPolling("legado", o => o.Query = "..."));
```

Regras do contrato: entrega ao menos uma vez com idempotência (`BatchId` = hash do payload + offset externo); ack só depois do Landing durável; checkpoints no Registry. Bibliotecas de apoio: Confluent.Kafka, RabbitMQ.Client e AWSSDK.SQS.
