using fraud_rule_engine_service.Domain.Rules;
using Microsoft.Extensions.Options;

namespace fraud_rule_engine_service.UnitTests.TestHelpers;

internal static class TestCurrencyConverter
{
    public static ICurrencyConverter ZarOnly { get; } = new ConfiguredCurrencyConverter(Options.Create(new FraudRuleOptions()));
}
