using System.Text;
using Confluent.Kafka;
using FraudEngine.Application.Contracts;

namespace FraudEngine.Infrastructure.Kafka;

/// <summary>
/// Dispatches a single consumed message to the <see cref="IMessageHandler"/> registered for
/// its `event-type` header. Keeping this separate from the consumer loop means the dispatch logic
/// can be unit tested without spinning up a real Kafka consumer.
/// </summary>
public sealed partial class MessageDispatcher(IMessageHandlerRegistry registry, ILogger<MessageDispatcher> logger)
    : IMessageDispatcher
{
    public async Task HandleAsync(ConsumeResult<string, byte[]> consumeResult, CancellationToken cancellationToken)
    {
        var eventType = GetHeader(consumeResult.Message.Headers, DomainEventHeaders.EventType);
        var correlationId = GetHeader(consumeResult.Message.Headers, DomainEventHeaders.CorrelationId);

        if (eventType is null)
        {
            LogMissingHeader(
                consumeResult.Topic, consumeResult.Partition.Value, consumeResult.Offset.Value, DomainEventHeaders.EventType);
            return;
        }

        if (!registry.TryGetHandler(eventType, out var handler))
        {
            LogNoHandler(eventType);
            return;
        }

        await handler.HandleAsync(consumeResult.Message.Value, correlationId, cancellationToken);
    }

    private static string? GetHeader(Headers? headers, string key)
    {
        if (headers is null || !headers.TryGetLastBytes(key, out var bytes))
        {
            return null;
        }

        return Encoding.UTF8.GetString(bytes);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Message on {Topic} partition {Partition} offset {Offset} has no '{Header}' header; skipping.")]
    private partial void LogMissingHeader(string topic, int partition, long offset, string header);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No handler registered for event type '{EventType}'; skipping.")]
    private partial void LogNoHandler(string eventType);
}
