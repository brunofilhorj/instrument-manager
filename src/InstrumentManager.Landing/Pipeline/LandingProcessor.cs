using InstrumentManager.Contracts;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Landing.Storage;
using InstrumentManager.Sources;
using InstrumentManager.Telemetry;

namespace InstrumentManager.Landing.Pipeline;

/// <summary>
/// Grava o payload imutável, persiste o lote e emite <c>raw.stored</c>.
/// Não confirma a entrega: quem chama só segue em frente depois que este método retorna.
/// Abre o span raiz do trace do lote, com o <c>CorrelationId</c> (o <c>BatchId</c>, sem outro informado) como atributo.
/// </summary>
public sealed class LandingProcessor(
    IRawStorage storage,
    IRawBatchStore batches,
    IRawStoredPublisher publisher,
    MapperRegistry mappers,
    TimeProvider time)
{
    public async Task<EventEnvelope<RawStored>> StoreAsync(
        EventEnvelope<RawReceived> received,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(received);
        if (received.Type != EventTypes.RawReceived)
            throw new InvalidOperationException($"Evento {received.Type} não é raw.received.");
        if (received.SchemaVersion != 1)
            throw new InvalidOperationException($"SchemaVersion {received.SchemaVersion} não é suportada.");

        using var activity = PipelineTracing.StartStage(
            "landing store",
            received.CorrelationId ?? received.Data.BatchId);
        activity?.SetTag(PipelineTracing.SourceIdTag, received.Data.SourceId);
        var payload = await ReadPayloadAsync(received.Data, cancellationToken);
        var hash = ContentHash.Sha256Hex(payload);
        if (!string.Equals(hash, ContentHash.Normalize(received.Data.Hash), StringComparison.Ordinal))
            throw new InvalidOperationException("O hash do payload não confere com raw.received.");

        var storedObject = await storage.PutAsync(payload, cancellationToken);
        var recordedAt = time.GetUtcNow();
        var (cadastralHash, cadastralChange) = await MarkCadastralAsync(received.Data, payload, cancellationToken);
        var batch = await batches.SaveAsync(
            new RawBatch(
                received.Data.BatchId,
                received.Data.SourceId,
                received.Data.Format,
                hash,
                storedObject.ObjectUri,
                storedObject.Size,
                recordedAt,
                cadastralHash,
                cadastralChange),
            cancellationToken);

        var stored = new EventEnvelope<RawStored>(
            Guid.CreateVersion7().ToString(),
            EventTypes.RawStored,
            1,
            $"{batch.SourceId}:{batch.BatchId}",
            recordedAt,
            received.CorrelationId ?? batch.BatchId,
            received.EventId,
            new RawStored(batch.SourceId, batch.BatchId, batch.ObjectUri, batch.Hash, batch.Size, batch.Format));

        await publisher.PublishAsync(stored, cancellationToken);
        return stored;
    }

    private async Task<(string? Hash, bool? Change)> MarkCadastralAsync(
        RawReceived received,
        byte[] payload,
        CancellationToken cancellationToken)
    {
        var cadastralHash = (mappers.Find(received.Format) as ICadastralFingerprint)?.CadastralHash(payload);
        if (cadastralHash is null)
            return (null, null);

        var previous = await batches.FindLatestCadastralHashAsync(
            received.SourceId,
            RawBatchKey.FromBatchId(received.BatchId),
            received.BatchId,
            cancellationToken);
        var changed = previous is null
            || !string.Equals(previous, cadastralHash, StringComparison.Ordinal);
        return (cadastralHash, changed);
    }

    private static async Task<byte[]> ReadPayloadAsync(RawReceived received, CancellationToken cancellationToken)
    {
        if (received.Payload is not null)
            return received.Payload;

        if (string.IsNullOrWhiteSpace(received.ClaimCheckUri))
            throw new InvalidOperationException("raw.received sem payload nem claim check.");

        if (!Uri.TryCreate(received.ClaimCheckUri, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeFile)
            throw new InvalidOperationException($"Claim check fora do disco local: {received.ClaimCheckUri}.");

        return await File.ReadAllBytesAsync(uri.LocalPath, cancellationToken);
    }
}
