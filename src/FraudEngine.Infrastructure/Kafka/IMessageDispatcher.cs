using Confluent.Kafka;

namespace FraudEngine.Infrastructure.Kafka;

public interface IMessageDispatcher
{
    Task HandleAsync(ConsumeResult<string, byte[]> consumeResult, CancellationToken cancellationToken);
}
