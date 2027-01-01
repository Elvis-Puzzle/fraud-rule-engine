using FraudEngine.Infrastructure.Kafka.Options;
using Microsoft.Extensions.Options;

namespace FraudEngine.Infrastructure.Kafka.Resilience;

/// <summary>
/// Cross-field rules that data annotations cannot express. The important one: retrying happens on
/// the consumer thread, so the worst-case time spent backing off must stay well inside
/// max.poll.interval.ms. If the consumer does not call Consume() within that interval the broker
/// assumes it is dead, removes it from the group and triggers a rebalance — retries would then
/// cause the very instability they were meant to absorb.
/// </summary>
public sealed class KafkaOptionsValidator : IValidateOptions<KafkaOptions>
{
    /// <summary>Fraction of max.poll.interval.ms the backoff sleeps may use; the rest is headroom for the handler itself.</summary>
    private const double MaxBudgetFraction = 0.5;

    public ValidateOptionsResult Validate(string? name, KafkaOptions options)
    {
        var retry = options.Retry;

        if (retry.MaxBackoffMilliseconds < retry.InitialBackoffMilliseconds)
        {
            return ValidateOptionsResult.Fail("Kafka:Retry:MaxBackoffMilliseconds must be >= InitialBackoffMilliseconds.");
        }

        var worstCaseBackoffMs = 0.0;
        // "<=": the extra one is the pause after a failed dead-letter publish.
        for (var attempt = 1; attempt <= retry.MaxAttempts; attempt++)
        {
            worstCaseBackoffMs += Math.Min(retry.MaxBackoffMilliseconds, retry.InitialBackoffMilliseconds * Math.Pow(2, attempt - 1));
        }

        var allowed = options.MaxPollIntervalMilliseconds * MaxBudgetFraction;
        return worstCaseBackoffMs > allowed
            ? ValidateOptionsResult.Fail(
                $"Worst-case retry backoff ({worstCaseBackoffMs:F0} ms) exceeds {MaxBudgetFraction:P0} of max.poll.interval.ms " +
                $"({options.MaxPollIntervalMilliseconds} ms); the consumer would be evicted from the group while retrying.")
            : ValidateOptionsResult.Success;
    }
}
