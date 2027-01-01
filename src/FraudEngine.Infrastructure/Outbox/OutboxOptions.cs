using System.ComponentModel.DataAnnotations;

namespace FraudEngine.Infrastructure.Outbox;

public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    /// <summary>How long the relay sleeps when there is nothing to publish.</summary>
    [Range(10, 60_000)]
    public int PollIntervalMilliseconds { get; init; } = 500;

    /// <summary>Maximum messages claimed (and held row-locked) per batch.</summary>
    [Range(1, 1_000)]
    public int BatchSize { get; init; } = 50;

    /// <summary>Upper bound of the exponential backoff applied while the broker keeps failing.</summary>
    [Range(100, 600_000)]
    public int MaxBackoffMilliseconds { get; init; } = 30_000;
}
