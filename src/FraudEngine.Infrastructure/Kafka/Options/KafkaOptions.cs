using System.ComponentModel.DataAnnotations;
using FraudEngine.Infrastructure.Kafka.Resilience;
using Microsoft.Extensions.Options;

namespace FraudEngine.Infrastructure.Kafka.Options;

public sealed class KafkaOptions
{
    public const string SectionName = "Kafka";

    [Required]
    public string BootstrapServers { get; init; } = "localhost:9092";

    [Required]
    public string ConsumerGroupId { get; init; } = "fraud-rule-engine-service";

    [Required]
    public string IncomingTopic { get; init; } = "transaction-categorized-events";

    [Required]
    public string DlqTopic { get; init; } = "transaction-categorized-events.dlq";

    [Required]
    public string FraudCaseRaisedTopic { get; init; } = "fraud-case-raised-events";

    /// <summary>
    /// Maximum time between Consume() calls before the broker evicts this consumer from the group.
    /// Kept explicit (it is also the librdkafka default) because the retry budget is validated against it.
    /// </summary>
    [Range(10_000, 3_600_000)]
    public int MaxPollIntervalMilliseconds { get; init; } = 300_000;

    [Required]
    [ValidateObjectMembers]
    public RetryOptions Retry { get; init; } = new();
}
