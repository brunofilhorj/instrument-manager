using InstrumentManager.Contracts;
using InstrumentManager.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Um host com dois consumidores do mesmo tipo de dado, como o do <c>im.dq.v1</c> e o do <c>im.admin.v1</c>:
/// os dois tópicos são lidos e cada um chega só ao próprio handler.
/// </summary>
[Collection(KafkaCollection.Name)]
public sealed class ConsumerRegistrationTests(KafkaFixture kafka)
{
    [Fact]
    public async Task Consumers_of_the_same_data_type_each_use_their_own_handler()
    {
        var firstTopic = await kafka.CreateTopicWithDeadLetterAsync("first");
        var secondTopic = await kafka.CreateTopicWithDeadLetterAsync("second");
        var json = new KafkaOptions { BootstrapServers = kafka.Options.BootstrapServers };
        var first = new FirstHandler();
        var second = new SecondHandler();
        var builder = Host.CreateApplicationBuilder();
        builder.Services
            .AddSingleton(first)
            .AddSingleton(second)
            .AddKafkaMessaging(json)
            .AddKafkaConsumer<object, FirstHandler>(OptionsFor(firstTopic))
            .AddKafkaConsumer<object, SecondHandler>(OptionsFor(secondTopic));
        using var host = builder.Build();

        await host.StartAsync();
        var producer = host.Services.GetRequiredService<IEventProducer<object>>();
        await producer.ProduceAsync(firstTopic, "for-first", Envelope("for-first"), CancellationToken.None);
        await producer.ProduceAsync(secondTopic, "for-second", Envelope("for-second"), CancellationToken.None);
        var received = await Task.WhenAll(first.Received, second.Received).WaitAsync(TimeSpan.FromSeconds(30));
        await host.StopAsync();

        Assert.Equal(["for-first", "for-second"], received);
    }

    private static KafkaConsumerOptions OptionsFor(string topic) => new() { Topic = topic, GroupId = "group-" + topic };

    private static EventEnvelope<object> Envelope(string subject) =>
        new(
            "evt-" + subject,
            EventTypes.InstrumentStatusChanged,
            1,
            subject,
            new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero),
            null,
            null,
            new InstrumentStatusChanged(subject, "Active", "Inactive", new DateOnly(2026, 12, 21)));

    private abstract class FirstMessageHandler : IEventHandler<object>
    {
        private readonly TaskCompletionSource<string> _received = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<string> Received => _received.Task;

        public Task HandleAsync(EventEnvelope<object> envelope, CancellationToken cancellationToken)
        {
            _received.TrySetResult(envelope.Subject);
            return Task.CompletedTask;
        }
    }

    private sealed class FirstHandler : FirstMessageHandler;

    private sealed class SecondHandler : FirstMessageHandler;
}
