using fraud_rule_engine_service.Kafka.Resilience;

namespace fraud_rule_engine_service.UnitTests.Kafka;

public class BackoffPolicyTests
{
    private static RetryOptions Options(int initial = 100, int max = 1_000) =>
        new() { MaxAttempts = 5, InitialBackoffMilliseconds = initial, MaxBackoffMilliseconds = max };

    [Theory]
    [InlineData(1, 100)]
    [InlineData(2, 200)]
    [InlineData(3, 400)]
    [InlineData(4, 800)]
    public void Delay_WithMaximumJitter_DoublesEachAttempt(int failedAttempt, int expectedMilliseconds)
    {
        var policy = new BackoffPolicy(Options(), () => 1.0);

        Assert.Equal(TimeSpan.FromMilliseconds(expectedMilliseconds), policy.Delay(failedAttempt));
    }

    [Fact]
    public void Delay_WithMinimumJitter_KeepsHalfTheCeilingAsAFloor()
    {
        var policy = new BackoffPolicy(Options(), () => 0.0);

        Assert.Equal(TimeSpan.FromMilliseconds(100), policy.Delay(2)); // ceiling 200 -> floor 100
    }

    [Fact]
    public void Delay_NeverExceedsTheConfiguredMaximum()
    {
        var policy = new BackoffPolicy(Options(max: 1_000), () => 1.0);

        Assert.Equal(TimeSpan.FromMilliseconds(1_000), policy.Delay(10));
    }

    [Fact]
    public void Delay_ForAbsurdAttemptNumbers_DoesNotOverflow()
    {
        var policy = new BackoffPolicy(Options(max: 1_000), () => 1.0);

        Assert.Equal(TimeSpan.FromMilliseconds(1_000), policy.Delay(10_000));
    }

    [Fact]
    public void Delay_WithRealRandomness_StaysBetweenHalfCeilingAndCeiling()
    {
        var policy = new BackoffPolicy(Options());

        for (var i = 0; i < 200; i++)
        {
            var delay = policy.Delay(3);
            Assert.InRange(delay.TotalMilliseconds, 200, 400);
        }
    }
}
