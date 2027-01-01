using fraud_rule_engine_service.Configuration;
using fraud_rule_engine_service.Domain.Models;
using fraud_rule_engine_service.Domain.Rules;
using fraud_rule_engine_service.UnitTests.TestHelpers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace fraud_rule_engine_service.UnitTests.Domain.Rules;

/// <summary>
/// Runs every rule exactly as production wires it up. Thresholds are in the base currency (ZAR here)
/// and "unusual hours" are local time, whatever currency or offset the transaction arrives in.
/// </summary>
public class CurrencyAndTimeZoneTests
{
    private static readonly DateTimeOffset Midday = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero); // 12:00 in Johannesburg

    private static List<string> TriggeredCodes(Transaction current, params Transaction[] history)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FraudRules:BaseCurrency"] = "ZAR",
            ["FraudRules:CurrencyRates:USD"] = "20",
            ["FraudRules:CurrencyRates:JPY"] = "0.1",
            ["FraudRules:UnusualHourTimeZone"] = "Africa/Johannesburg"
        }).Build();

        using var provider = new ServiceCollection().AddFraudRuleEngine(configuration).BuildServiceProvider();
        var context = new TransactionEvaluationContext { Current = current, RecentHistory = history };

        return provider.GetServices<IFraudRule>()
            .Select(rule => rule.Evaluate(context))
            .Where(result => result.Triggered)
            .Select(result => result.RuleCode)
            .ToList();
    }

    [Theory]
    [InlineData("USD", 2_499, false)] // R49,980
    [InlineData("USD", 2_500, true)]  // R50,000
    [InlineData("usd", 2_500, true)]  // currency codes are not case-sensitive
    [InlineData("JPY", 60_000, false)] // only R6,000, although the raw number is above 50,000
    public void HighValue_ComparesTheBaseCurrencyAmount(string currency, decimal amount, bool expected) =>
        TriggeredCodes(TransactionFactory.Default(amount: amount, currency: currency, occurredAt: Midday))
            .Contains("HIGH_VALUE").ShouldBe(expected);

    [Fact]
    public void NewPayee_ComparesTheBaseCurrencyAmount() =>
        TriggeredCodes(TransactionFactory.Default(amount: 1_000m, currency: "USD", isNewPayee: true, occurredAt: Midday))
            .ShouldContain("NEW_PAYEE_LARGE_TRANSFER");

    [Fact]
    public void Structuring_AddsUpMixedCurrenciesInTheBaseCurrency() =>
        // R9,000 + $400 (R8,000) + R9,000 = R26,000. Adding the raw numbers gives only 18,400.
        TriggeredCodes(
                TransactionFactory.Default(transactionId: "now", amount: 9_000m, occurredAt: Midday),
                TransactionFactory.Default(transactionId: "h-1", amount: 400m, currency: "USD", occurredAt: Midday.AddMinutes(-20)),
                TransactionFactory.Default(transactionId: "h-2", amount: 9_000m, occurredAt: Midday.AddMinutes(-30)))
            .ShouldContain("STRUCTURING");

    [Fact]
    public void Duplicate_SameNumberInAnotherCurrency_IsNotADuplicate() =>
        TriggeredCodes(
                TransactionFactory.Default(transactionId: "now", amount: 500m, currency: "ZAR", occurredAt: Midday),
                TransactionFactory.Default(transactionId: "h-1", amount: 500m, currency: "USD", occurredAt: Midday.AddSeconds(-30)))
            .ShouldNotContain("DUPLICATE");

    [Theory]
    [InlineData("2025-12-31T23:00:00Z", true)]       // 01:00 in Johannesburg
    [InlineData("2026-01-01T01:59:00Z", true)]       // 03:59
    [InlineData("2026-01-01T02:00:00Z", false)]      // 04:00: the end hour is outside the window
    [InlineData("2026-01-01T01:00:00+02:00", true)]  // the sender's offset makes no difference
    public void UnusualHour_UsesLocalTimeNotUtc(string occurredAt, bool expected) =>
        TriggeredCodes(TransactionFactory.Default(
                amount: 6_000m, occurredAt: DateTimeOffset.Parse(occurredAt, System.Globalization.CultureInfo.InvariantCulture)))
            .Contains("UNUSUAL_HOUR").ShouldBe(expected);

    [Fact]
    public void UnknownCurrency_RaisesAReviewInsteadOfPassingSilently() =>
        TriggeredCodes(TransactionFactory.Default(amount: 1m, currency: "XTS", occurredAt: Midday))
            .ShouldBe(["UNSUPPORTED_CURRENCY"]);

    [Fact]
    public void KnownCurrency_SmallAmountAtMidday_TriggersNothing() =>
        TriggeredCodes(TransactionFactory.Default(amount: 10m, currency: "USD", occurredAt: Midday)).ShouldBeEmpty();
}
