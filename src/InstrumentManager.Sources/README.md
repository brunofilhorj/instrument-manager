# InstrumentManager.Sources

Anticorrupção na entrada. Um adaptador por transporte implementa `IInstrumentSource`. Um mapeador por formato implementa `IInstrumentMapper`. O núcleo nunca vê o payload do fornecedor.

Os tipos do contrato estão neste assembly. O texto de referência continua sendo [`docs/spec/05-contrato-net.md`](../../docs/spec/05-contrato-net.md). `IdentifierRef.Type` usa o `IdentifierType` do domínio. As fixtures reais ficam em `samples/inoa/` e `samples/nelogica/`.

## Quando usar

Para receber Kafka, arquivo, REST ou outro transporte e transformar o lote bruto em claims. O Normalizer depende deste projeto por isso.

## Quando não usar

Não resolva survivorship aqui e não grave o instrumento. O ack do adaptador só acontece depois que o Landing persistiu o envelope.

## Componentes

`IInstrumentSource` entrega o bruto. `PublishAsync` no contexto só conclui depois do Landing. `IInstrumentMapper.MapAsync` é função pura sobre `RawEnvelope` e devolve um `InstrumentClaimSet` por instrumento do lote.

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
    IAsyncEnumerable<InstrumentClaimSet> MapAsync(RawEnvelope raw, CancellationToken ct);
}

public sealed record InstrumentClaimSet(
    InstrumentKind Kind, IReadOnlyList<IdentifierRef> Identifiers,
    IReadOnlyList<Claim> Claims, DateTimeOffset ObservedAt,
    IReadOnlyList<PriceObservation>? Prices = null);

public sealed record Claim(
    string Path, JsonElement Value, DateTimeOffset? ValidFrom, double? Confidence);
```

O mapeador do Inoa para ação e CDB usa os arquivos de `samples/inoa/`. Sentinelas (`0`, `Unset`, `2999-12-31`, `9999-12-31`, `1753-01-01`) significam desconhecido. Não mapeie `author` nem `lastEditor`.

```csharp
await foreach (var claimSet in mapper.MapAsync(raw, cancellationToken))
{
    // identificadores normalizados + claims; a identidade é do Normalizer
}
```
