using Confluent.Kafka;
using FraudEngine.Infrastructure.Kafka.Options;
using Microsoft.Extensions.Options;

namespace FraudEngine.Infrastructure.Kafka;

/// <summary>Thin wrapper around a single, shared Confluent.Kafka producer instance.</summary>
public sealed partial class KafkaProducerService : IKafkaProducerService, IDisposable
{
    private readonly IProducer<string, byte[]> _producer;
    private readonly ILogger<KafkaProducerService> _logger;

    public KafkaProducerService(IOptions<KafkaOptions> options, ILogger<KafkaProducerService> logger)
    {
        _logger = logger;
        var config = new ProducerConfig
        {
            BootstrapServers = options.Value.BootstrapServers,
            EnableIdempotence = true,
            Acks = Acks.All,
            // Bound how long a publish can hang on an unreachable broker. The outbox relay holds
            // database row locks while it publishes, so an unbounded wait would stall the batch.
            MessageTimeoutMs = 15_000
        };
        _producer = new ProducerBuilder<string, byte[]>(config).Build();
    }

    public async Task PublishAsync(
        string topic,
        string key,
        byte[] value,
        IReadOnlyDictionary<string, string>? headers,
        CancellationToken cancellationToken)
    {
        var message = new Message<string, byte[]>
        {
            Key = key,
            Value = value,
            Headers = ToKafkaHeaders(headers)
        };

        var result = await _producer.ProduceAsync(topic, message, cancellationToken);
        LogPublished(result.Topic, result.Partition.Value, result.Offset.Value);
    }

    private static Headers? ToKafkaHeaders(IReadOnlyDictionary<string, string>? headers)
    {
        if (headers is null || headers.Count == 0)
        {
            return null;
        }

        var kafkaHeaders = new Headers();
        foreach (var (key, value) in headers)
        {
            kafkaHeaders.Add(key, System.Text.Encoding.UTF8.GetBytes(value));
        }

        return kafkaHeaders;
    }

    public void Dispose() => _producer.Dispose();

    [LoggerMessage(Level = LogLevel.Debug, Message = "Published message to {Topic} partition {Partition} offset {Offset}.")]
    private partial void LogPublished(string topic, int partition, long offset);
}
