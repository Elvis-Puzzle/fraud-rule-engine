using System.Text;
using Confluent.Kafka;
using FraudEngine.Application.Contracts;
using FraudEngine.Infrastructure.Kafka;
using Microsoft.Extensions.Logging;
using Moq;

namespace FraudEngine.UnitTests.Kafka;

public class MessageDispatcherTests
{
    private static ConsumeResult<string, byte[]> BuildConsumeResult(IReadOnlyDictionary<string, string>? headers = null)
    {
        var kafkaHeaders = new Headers();
        if (headers is not null)
        {
            foreach (var (key, value) in headers)
            {
                kafkaHeaders.Add(key, Encoding.UTF8.GetBytes(value));
            }
        }

        return new ConsumeResult<string, byte[]>
        {
            Topic = "transaction-categorized-events",
            Partition = new Partition(0),
            Offset = new Offset(0),
            Message = new Message<string, byte[]>
            {
                Key = "acc-1",
                Value = "{}"u8.ToArray(),
                Headers = kafkaHeaders
            }
        };
    }

    private static MessageDispatcher CreateHandler(IMessageHandlerRegistry registry) =>
        new(registry, new LoggerFactory().CreateLogger<MessageDispatcher>());

    [Fact]
    public async Task HandleAsync_NoEventTypeHeader_DoesNotLookUpAHandler()
    {
        var registry = new Mock<IMessageHandlerRegistry>();
        var handler = CreateHandler(registry.Object);

        await handler.HandleAsync(BuildConsumeResult(), CancellationToken.None);

        registry.Verify(r => r.TryGetHandler(It.IsAny<string>(), out It.Ref<IMessageHandler?>.IsAny), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_UnregisteredEventType_DoesNotThrowAndDoesNotInvokeAnyHandler()
    {
        var eventHandler = new Mock<IMessageHandler>();
        var registry = new Mock<IMessageHandlerRegistry>();
        IMessageHandler? unused = null;
        registry.Setup(r => r.TryGetHandler("unknown-event", out unused)).Returns(false);

        var handler = CreateHandler(registry.Object);
        var consumeResult = BuildConsumeResult(new Dictionary<string, string> { [DomainEventHeaders.EventType] = "unknown-event" });

        await handler.HandleAsync(consumeResult, CancellationToken.None);

        eventHandler.Verify(h => h.HandleAsync(It.IsAny<byte[]>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_RegisteredEventType_InvokesTheMatchingHandlerWithPayloadAndCorrelationId()
    {
        var eventHandler = new Mock<IMessageHandler>();
        IMessageHandler? resolved = eventHandler.Object;
        var registry = new Mock<IMessageHandlerRegistry>();
        registry.Setup(r => r.TryGetHandler(TransactionCategorizedEvent.EventType, out resolved)).Returns(true);

        var handler = CreateHandler(registry.Object);
        var consumeResult = BuildConsumeResult(new Dictionary<string, string>
        {
            [DomainEventHeaders.EventType] = TransactionCategorizedEvent.EventType,
            [DomainEventHeaders.CorrelationId] = "corr-123"
        });

        await handler.HandleAsync(consumeResult, CancellationToken.None);

        eventHandler.Verify(h => h.HandleAsync(consumeResult.Message.Value, "corr-123", It.IsAny<CancellationToken>()), Times.Once);
    }
}
