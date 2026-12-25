# InstrumentManager.Sources

Anticorrupção na entrada. Um adaptador por transporte implementa `IInstrumentSource`. Um mapeador por formato implementa `IInstrumentMapper`. O núcleo nunca vê o payload do fornecedor.

Os tipos do contrato estão neste assembly. O texto de referência continua sendo [`docs/spec/05-contrato-net.md`](../../docs/spec/05-contrato-net.md). `IdentifierRef.Type` usa o `IdentifierType` do domínio. As fixtures reais ficam em `samples/inoa/` e `samples/nelogica/`.

## Quando usar

Para receber Kafka, arquivo, REST ou outro transporte e transformar o lote bruto em claims. O Normalizer depende deste projeto por isso.

## Quando não usar

Não resolva survivorship aqui e não grave o instrumento. O ack do adaptador só acontece depois que o Landing persistiu o envelope.

## Componentes

`IInstrumentSource` entrega o bruto; `FileInstrumentSource` lê os JSON de uma pasta para qualquer fonte, com o id e o formato vindos da configuração. `PublishAsync` no contexto só conclui depois do Landing. `IInstrumentMapper.Map` é função pura sobre `RawEnvelope`, recebe o "hoje" de quem chama e devolve um `MappingResult` por item: claim set, item de enriquecimento ou descarte com motivo. O `EnrichmentMapper` lê o formato canônico `enrichment.v1+json`, para qualquer fonte. O `MapperRegistry` escolhe o mapeador pelo formato; `Discover` acha os deste assembly, que precisam de construtor sem parâmetros. `ICadastralFingerprint` é opcional e dá ao Landing o hash cadastral. `PayloadValues` normaliza texto, ISIN e CNPJ para todos os mapeadores; um mapeador não usa código da pasta de outra fonte.

```csharp
public interface IInstrumentSource
{
    string SourceId { get; }
    SourceCapabilities Capabilities { get; }
    Task StartAsync(ISourceContext ctx, CancellationToken ct);
    Task StopAsync(CancellationToken ct);
    Task<SourceHealth> CheckHealthAsync(CancellationToken ct);
}

public sealed record RawEnvelope(
    string SourceId, string BatchId, string Format,
    ReadOnlyMemory<byte> Payload, DateTimeOffset ReceivedAt,
    string? ExternalOffset, IReadOnlyDictionary<string, string> Headers);

public interface IInstrumentMapper
{
    string Format { get; }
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

public sealed record Claim(
    string Path, JsonElement Value, DateTimeOffset? ValidFrom, double? Confidence);
```

O mapeador do Inoa para ação e renda fixa usa os arquivos de `samples/inoa/`. Sentinelas (`0`, `Unset`, `2999-12-31`, `9999-12-31`, `1753-01-01`) significam desconhecido. Não mapeie `author` nem `lastEditor`.

```csharp
var mappers = MapperRegistry.Discover();
foreach (var claimSet in mappers.Require(raw.Format).Map(raw, today).ClaimSets())
{
    // identificadores normalizados + claims; a identidade é do Normalizer
}
```
