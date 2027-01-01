using System.Diagnostics.CodeAnalysis;

namespace FraudEngine.Infrastructure.Kafka;

public sealed class MessageHandlerRegistry : IMessageHandlerRegistry
{
    private readonly Dictionary<string, IMessageHandler> _handlers;

    public MessageHandlerRegistry(IEnumerable<IMessageHandler> handlers)
    {
        _handlers = new Dictionary<string, IMessageHandler>(StringComparer.OrdinalIgnoreCase);
        foreach (var handler in handlers)
        {
            if (!_handlers.TryAdd(handler.EventType, handler))
            {
                throw new InvalidOperationException(
                    $"Duplicate event handler registration for event type '{handler.EventType}'.");
            }
        }
    }

    public bool TryGetHandler(string eventType, [NotNullWhen(true)] out IMessageHandler? handler) =>
        _handlers.TryGetValue(eventType, out handler);
}
