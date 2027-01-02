using FraudEngine.Domain.Models;
using FraudEngine.Domain.Rules;
using FraudEngine.UnitTests.TestHelpers;
using Shouldly;

namespace FraudEngine.UnitTests.Library;

/// <summary>The library as another team uses it: build a rule set, hand it a transaction and history, read the answer.</summary>
public class RuleSetTests
{
    private static readonly DateTimeOffset Midday = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

    private static Transaction Current(decimal amount = 100m, string? merchantCategoryCode = "5411") =>
        TransactionFactory.Default(transactionId: "current", amount: amount, merchantCategoryCode: merchantCategoryCode, occurredAt: Midday);

    private sealed class FixedRule(string code, int score) : IFraudRule
    {
        public string Code => code;
        public string Name => code;
        public RuleEvaluationResult Evaluate(TransactionEvaluationContext context) =>
            RuleEvaluationResult.Trigger(code, code, score, "fixed");
    }

    private static RuleSet Only(params int[] scores) =>
        new(1, new FraudRuleOptions(), [.. scores.Select((score, i) => new FixedRule($"R{i}", score))]);

    [Fact]
    public void Evaluate_NothingTriggers_IsNotFlagged()
    {
        var result = RuleSet.Create(3, new FraudRuleOptions()).Evaluate(Current(), []);

        result.IsFlagged.ShouldBeFalse();
        result.Score.ShouldBe(0);
        result.Severity.ShouldBe(FraudSeverity.None);
        result.SettingsVersion.ShouldBe(3);
    }

    [Theory]
    [InlineData(new[] { 39 }, 39, FraudSeverity.Low)]
    [InlineData(new[] { 40 }, 40, FraudSeverity.Medium)]
    [InlineData(new[] { 65 }, 65, FraudSeverity.High)]
    [InlineData(new[] { 85 }, 85, FraudSeverity.Critical)]
    [InlineData(new[] { 60, 80 }, 85, FraudSeverity.Critical)] // highest score, plus 5 for each extra rule
    [InlineData(new[] { 95, 95, 95 }, 100, FraudSeverity.Critical)]
    public void Evaluate_CombinesScoresIntoOneScoreAndSeverity(int[] scores, int expectedScore, FraudSeverity expectedSeverity)
    {
        var result = Only(scores).Evaluate(Current(), []);

        result.Score.ShouldBe(expectedScore);
        result.Severity.ShouldBe(expectedSeverity);
        result.TriggeredRules.Count.ShouldBe(scores.Length);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void Evaluate_RuleReturnsAScoreOutOfRange_Fails(int score) =>
        Should.Throw<InvalidOperationException>(() => Only(score).Evaluate(Current(), []))
            .Message.ShouldContain("R0");

    /// <summary>A caller may pass everything it has. Other accounts and the transaction itself must not count.</summary>
    [Fact]
    public void Evaluate_IgnoresOtherAccountsAndTheTransactionItself()
    {
        var current = Current(amount: 9_000m);
        Transaction[] history =
        [
            current,
            current with { TransactionId = "a", AccountId = "someone-else" },
            current with { TransactionId = "b", AccountId = "someone-else" }
        ];
        var seen = new List<int>();
        var set = new RuleSet(1, new FraudRuleOptions(), [new SpyRule(seen)]);

        set.Evaluate(current, history);

        seen.ShouldBe([0]);
    }

    private sealed class SpyRule(List<int> seen) : IFraudRule
    {
        public string Code => "SPY";
        public string Name => "Spy";
        public RuleEvaluationResult Evaluate(TransactionEvaluationContext context)
        {
            seen.Add(context.RecentHistory.Count);
            return RuleEvaluationResult.NotTriggered(Code, Name);
        }
    }

    private sealed class LargeInBaseCurrencyRule(ICurrencyConverter currency) : IFraudRule
    {
        public string Code => "OWN_RULE";
        public string Name => "Own rule";
        public RuleEvaluationResult Evaluate(TransactionEvaluationContext context) =>
            currency.TryConvertToBase(context.Current.Amount, context.Current.Currency, out var amount) && amount > 10
                ? RuleEvaluationResult.Trigger(Code, Name, 50, "own")
                : RuleEvaluationResult.NotTriggered(Code, Name);
    }

    [Fact]
    public void Create_CanAddYourOwnRule_ThatUsesTheSameExchangeRates()
    {
        var set = RuleSet.Create(1, new FraudRuleOptions { CurrencyRates = new() { ["USD"] = 20m } },
            currency => [new LargeInBaseCurrencyRule(currency)]);

        var result = set.Evaluate(Current(amount: 1m) with { Currency = "USD" }, []); // R20

        result.TriggeredRules.Select(r => r.RuleCode).ShouldBe(["OWN_RULE"]);
        set.Rules.Count.ShouldBe(10);
    }

    [Fact]
    public void Create_OwnRuleReusingABuiltInCode_IsRefused() =>
        Should.Throw<ArgumentException>(() => RuleSet.Create(1, new FraudRuleOptions(), _ => [new FixedRule("HIGH_VALUE", 10)]))
            .Message.ShouldContain("HIGH_VALUE");
}
