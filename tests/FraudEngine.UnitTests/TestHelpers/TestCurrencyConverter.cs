using FraudEngine.Domain.Rules;
using Microsoft.Extensions.Options;

namespace FraudEngine.UnitTests.TestHelpers;

internal static class TestCurrencyConverter
{
    public static ICurrencyConverter ZarOnly { get; } = new ConfiguredCurrencyConverter(Options.Create(new FraudRuleOptions()));
}
