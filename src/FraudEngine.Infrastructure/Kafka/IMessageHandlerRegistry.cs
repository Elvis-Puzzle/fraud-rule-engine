using System.Diagnostics.CodeAnalysis;

namespace FraudEngine.Infrastructure.Kafka;

public interface IMessageHandlerRegistry
{
    bool TryGetHandler(string eventType, [NotNullWhen(true)] out IMessageHandler? handler);
}
