namespace FraudEngine.Infrastructure.Kafka.Resilience;

/// <summary>
/// Exponential backoff with "equal jitter": the delay is half the exponential ceiling plus a random
/// amount up to the other half. Pure exponential makes every consumer instance retry in lock-step
/// against a recovering dependency; jitter spreads them out, and keeping a floor (rather than
/// "full jitter" down to zero) guarantees the dependency a minimum breathing space.
/// </summary>
public sealed class BackoffPolicy(RetryOptions options, Func<double>? nextRandom = null)
{
    private readonly Func<double> _nextRandom = nextRandom ?? Random.Shared.NextDouble;

    /// <param name="failedAttempt">1-based number of the attempt that just failed.</param>
    public TimeSpan Delay(int failedAttempt)
    {
        // Clamp the exponent so 2^n cannot overflow a double into infinity for absurd inputs.
        var exponent = Math.Clamp(failedAttempt - 1, 0, 30);
        var ceiling = Math.Min(options.MaxBackoffMilliseconds, options.InitialBackoffMilliseconds * Math.Pow(2, exponent));
        var jittered = (ceiling / 2) + (ceiling / 2 * _nextRandom());
        return TimeSpan.FromMilliseconds(jittered);
    }
}
