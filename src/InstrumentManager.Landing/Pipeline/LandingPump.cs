namespace InstrumentManager.Landing.Pipeline;

/// <summary>
/// Consome <c>raw.received</c> e só dá ack depois da gravação durável e do <c>raw.stored</c>.
/// </summary>
public sealed class LandingPump(IRawReceivedInbox inbox, LandingProcessor processor)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await foreach (var delivery in inbox.ReadAllAsync(cancellationToken))
        {
            try
            {
                await processor.StoreAsync(delivery.Envelope, cancellationToken);
                delivery.Acknowledge();
            }
            catch (Exception exception)
            {
                delivery.Fail(exception);
            }
        }
    }
}
