using FraudEngine.Domain.Rules;

namespace FraudEngine.UnitTests.TestHelpers;

internal static class TestCurrencyConverter
{
    public static ICurrencyConverter ZarOnly { get; } = new ConfiguredCurrencyConverter(new FraudRuleOptions());
}
