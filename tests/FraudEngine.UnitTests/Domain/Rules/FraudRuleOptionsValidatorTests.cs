using FraudEngine.Domain.Rules;
using Shouldly;

namespace FraudEngine.UnitTests.Domain.Rules;

public class FraudRuleOptionsValidatorTests
{
    [Fact]
    public void Validate_DefaultOptions_Succeeds()
    {
        var result = FraudRuleOptionsValidator.Validate(new FraudRuleOptions());

        result.ShouldBeEmpty();
    }

    [Fact]
    public void Validate_SubThresholdAboveAggregateThreshold_Fails()
    {
        var options = new FraudRuleOptions
        {
            StructuringSubThreshold = 30_000m,
            StructuringAggregateThreshold = 25_000m
        };

        var result = FraudRuleOptionsValidator.Validate(options);

        result.ShouldNotBeEmpty();
        result.ShouldContain(f => f.Contains(nameof(FraudRuleOptions.StructuringSubThreshold)));
    }

    [Fact]
    public void Validate_SubThresholdEqualToAggregateThreshold_Fails()
    {
        var options = new FraudRuleOptions
        {
            StructuringSubThreshold = 25_000m,
            StructuringAggregateThreshold = 25_000m
        };

        var result = FraudRuleOptionsValidator.Validate(options);

        result.ShouldNotBeEmpty();
    }

    [Fact]
    public void Validate_UnusualHourStartEqualsEnd_Fails()
    {
        var options = new FraudRuleOptions
        {
            UnusualHourStart = 5,
            UnusualHourEnd = 5
        };

        var result = FraudRuleOptionsValidator.Validate(options);

        result.ShouldNotBeEmpty();
        result.ShouldContain(f => f.Contains(nameof(FraudRuleOptions.UnusualHourStart)));
    }

    public static TheoryData<FraudRuleOptions, string> InvalidOptions => new()
    {
        { new FraudRuleOptions { UnusualHourTimeZone = "Africa/Nowhere" }, nameof(FraudRuleOptions.UnusualHourTimeZone) },
        { new FraudRuleOptions { CurrencyRates = new() { ["USD"] = 0m } }, nameof(FraudRuleOptions.CurrencyRates) },
        { new FraudRuleOptions { CurrencyRates = new() { ["zar"] = 2m } }, nameof(FraudRuleOptions.CurrencyRates) },
        { new FraudRuleOptions { HistoryLookbackMinutes = 60 }, nameof(FraudRuleOptions.HistoryLookbackMinutes) }
    };

    [Theory]
    [MemberData(nameof(InvalidOptions))]
    public void Validate_SettingThatWouldMisleadARule_Fails(FraudRuleOptions options, string setting)
    {
        var result = FraudRuleOptionsValidator.Validate(options);

        result.ShouldNotBeEmpty();
        result.ShouldContain(f => f.Contains(setting));
    }
}
