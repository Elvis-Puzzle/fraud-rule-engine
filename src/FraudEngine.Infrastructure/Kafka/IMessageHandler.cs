namespace FraudEngine.Infrastructure.Kafka;

/// <summary>One handler per inbound event type, looked up by the `event-type` header via <see cref="IMessageHandlerRegistry"/>.</summary>
public interface IMessageHandler
{
    string EventType { get; }

    Task HandleAsync(byte[] payload, string? correlationId, CancellationToken cancellationToken);
}
