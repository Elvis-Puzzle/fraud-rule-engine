using FraudEngine.Infrastructure.Kafka.Options;
using FraudEngine.Infrastructure.Kafka.Resilience;

namespace FraudEngine.UnitTests.Kafka;

public class KafkaOptionsValidatorTests
{
    private readonly KafkaOptionsValidator _validator = new();

    [Fact]
    public void Validate_Defaults_Succeed() =>
        Assert.True(_validator.Validate(null, new KafkaOptions()).Succeeded);

    [Fact]
    public void Validate_RetryBudgetThatWouldBlowMaxPollInterval_Fails()
    {
        var options = new KafkaOptions
        {
            MaxPollIntervalMilliseconds = 60_000,
            Retry = new RetryOptions { MaxAttempts = 10, InitialBackoffMilliseconds = 10_000, MaxBackoffMilliseconds = 30_000 }
        };

        var result = _validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("max.poll.interval", result.FailureMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Validate_MaxBackoffBelowInitial_Fails()
    {
        var options = new KafkaOptions
        {
            Retry = new RetryOptions { MaxAttempts = 3, InitialBackoffMilliseconds = 5_000, MaxBackoffMilliseconds = 1_000 }
        };

        Assert.True(_validator.Validate(null, options).Failed);
    }
}
