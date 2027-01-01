using System.ComponentModel.DataAnnotations;

namespace FraudEngine.Infrastructure.Kafka.Resilience;

/// <summary>
/// In-place retry settings for transient handler failures. Retries happen on the consumer thread,
/// so the whole retry budget is bounded and validated against max.poll.interval.ms
/// (see <see cref="KafkaOptionsValidator"/>).
/// </summary>
public sealed class RetryOptions
{
    /// <summary>Total tries including the first one. 1 disables retrying.</summary>
    [Range(1, 20)]
    public int MaxAttempts { get; init; } = 5;

    [Range(0, 60_000)]
    public int InitialBackoffMilliseconds { get; init; } = 200;

    [Range(0, 300_000)]
    public int MaxBackoffMilliseconds { get; init; } = 10_000;
}
