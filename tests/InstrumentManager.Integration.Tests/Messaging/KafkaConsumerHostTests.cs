using System.Text;
using InstrumentManager.Contracts;
using InstrumentManager.Messaging;
using Microsoft.Extensions.Logging.Abstractions;

namespace InstrumentManager.Integration.Tests.Messaging;

[Collection(KafkaCollection.Name)]
public sealed class KafkaConsumerHostTests(KafkaFixture kafka)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly JsonEventSerializer<InstrumentStatusChanged> _serializer = new();

    [Fact]
    public async Task Produced_envelope_reaches_the_handler_with_key_and_headers()
    {
        var topic = await kafka.CreateTopicWithDeadLetterAsync("delivery");
        var handler = new RecordingHandler();
        var envelope = StatusChanged("instr-1");

        await using (await StartConsumerAsync(topic, handler))
        {
            await ProduceAsync(topic, envelope);
            await handler.WaitForAsync(1);
        }

        Assert.Equal(envelope, Assert.Single(handler.Handled));
        var raw = Assert.Single(kafka.ReadFromStart(topic, 1, Timeout));
        Assert.Equal("instr-1", raw.Message.Key);
        Assert.Equal(envelope.EventId, raw.Message.Headers.GetString(MessageHeaders.EventId));
        Assert.Equal(EventTypes.InstrumentStatusChanged, raw.Message.Headers.GetString(MessageHeaders.Type));
        Assert.Equal("1", raw.Message.Headers.GetString(MessageHeaders.SchemaVersion));
        Assert.Equal("batch-1", raw.Message.Headers.GetString(MessageHeaders.CorrelationId));
    }

    [Fact]
    public async Task Transient_failure_is_retried_until_the_handler_succeeds()
    {
        var topic = await kafka.CreateTopicWithDeadLetterAsync("retry");
        var handler = new RecordingHandler(failuresBeforeSuccess: 2);

        await using (await StartConsumerAsync(topic, handler))
        {
            await ProduceAsync(topic, StatusChanged("instr-1"));
            await handler.WaitForAsync(1);
        }

        Assert.Equal(3, handler.Attempts);
        Assert.Single(handler.Handled);
        Assert.Empty(kafka.ReadFromStart(DeadLetterTopic.For(topic), 1, TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task Message_without_commit_is_redelivered_after_a_restart()
    {
        var topic = await kafka.CreateTopicWithDeadLetterAsync("redelivery");
        var stuck = new BlockingHandler();

        await using (await StartConsumerAsync(topic, stuck))
        {
            await ProduceAsync(topic, StatusChanged("instr-1"));
            await stuck.Started.Task.WaitAsync(Timeout);
        }

        var handler = new RecordingHandler();
        await using (await StartConsumerAsync(topic, handler))
            await handler.WaitForAsync(1);

        Assert.Equal("instr-1", Assert.Single(handler.Handled).Subject);
    }

    [Fact]
    public async Task Exhausted_retries_send_the_message_to_the_dlq_and_the_next_one_is_processed()
    {
        var topic = await kafka.CreateTopicWithDeadLetterAsync("dlq");
        var poisoned = StatusChanged("poisoned");
        var handler = new RecordingHandler(failingSubject: poisoned.Subject);

        await using (await StartConsumerAsync(topic, handler))
        {
            await ProduceAsync(topic, poisoned);
            await ProduceAsync(topic, StatusChanged("healthy"));
            await handler.WaitForAsync(1);
        }

        Assert.Equal("healthy", Assert.Single(handler.Handled).Subject);
        var dead = Assert.Single(kafka.ReadFromStart(DeadLetterTopic.For(topic), 1, Timeout));
        Assert.Equal("poisoned", dead.Message.Key);
        Assert.Equal(poisoned.EventId, dead.Message.Headers.GetString(MessageHeaders.EventId));
        Assert.Equal(topic, dead.Message.Headers.GetString(MessageHeaders.DeadLetterTopic));
        Assert.Equal("0", dead.Message.Headers.GetString(MessageHeaders.DeadLetterPartition));
        Assert.Equal("0", dead.Message.Headers.GetString(MessageHeaders.DeadLetterOffset));
        Assert.Contains(RecordingHandler.FailureMessage, dead.Message.Headers.GetString(MessageHeaders.DeadLetterReason));
    }

    [Fact]
    public async Task Message_that_does_not_deserialize_goes_straight_to_the_dlq()
    {
        var topic = await kafka.CreateTopicWithDeadLetterAsync("undecodable");
        var handler = new RecordingHandler();
        using var producer = MessagingServiceCollectionExtensions.BuildProducer(kafka.Options);

        await using (await StartConsumerAsync(topic, handler))
        {
            await producer.ProduceAsync(topic, new() { Key = "broken", Value = Encoding.UTF8.GetBytes("not json") });
            var dead = Assert.Single(kafka.ReadFromStart(DeadLetterTopic.For(topic), 1, Timeout));
            Assert.Equal("broken", dead.Message.Key);
        }

        Assert.Equal(0, handler.Attempts);
    }

    private async Task ProduceAsync(string topic, EventEnvelope<InstrumentStatusChanged> envelope)
    {
        using var producer = MessagingServiceCollectionExtensions.BuildProducer(kafka.Options);
        var eventProducer = new KafkaEventProducer<InstrumentStatusChanged>(producer, _serializer);
        await eventProducer.ProduceAsync(topic, envelope.Subject, envelope, CancellationToken.None);
    }

    private async Task<RunningConsumer> StartConsumerAsync(string topic, IEventHandler<InstrumentStatusChanged> handler)
    {
        var producer = MessagingServiceCollectionExtensions.BuildProducer(kafka.Options);
        var host = new KafkaConsumerHost<InstrumentStatusChanged>(
            kafka.Options,
            new KafkaConsumerOptions { Topic = topic, GroupId = "group-" + topic, RetryDelay = TimeSpan.FromMilliseconds(10) },
            _serializer,
            handler,
            new DeadLetterPublisher(producer),
            NullLogger<KafkaConsumerHost<InstrumentStatusChanged>>.Instance);
        await host.StartAsync(CancellationToken.None);
        return new RunningConsumer(host, producer);
    }

    private static EventEnvelope<InstrumentStatusChanged> StatusChanged(string instrumentId) =>
        new(
            "evt-" + Guid.CreateVersion7().ToString("n"),
            EventTypes.InstrumentStatusChanged,
            1,
            instrumentId,
            new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero),
            "batch-1",
            null,
            new InstrumentStatusChanged(instrumentId, "Active", "Inactive", new DateOnly(2026, 12, 16)));
}
