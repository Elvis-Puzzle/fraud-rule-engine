using FraudEngine.Domain.Models;
using FraudEngine.Domain.Rules;

var rules = RuleSet.Create(
    version: 1,
    new FraudRuleOptions { BlacklistedMerchantCategoryCodes = ["7995"] },
    _ => [new CardNotPresentAbroadRule()]);

var lunch = new Transaction
{
    TransactionId = "t-1",
    AccountId = "a-1",
    CustomerId = "c-1",
    Amount = 120m,
    Currency = "ZAR",
    Category = "dining",
    Channel = TransactionChannel.Pos,
    MerchantName = "Corner Cafe",
    MerchantCategoryCode = "5812",
    CountryCode = "ZA",
    OccurredAt = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)
};

var ok = Check("Lunch", lunch, FraudSeverity.None)
    & Check("Betting site", lunch with { TransactionId = "t-2", MerchantName = "Lucky Bets", MerchantCategoryCode = "7995" }, FraudSeverity.High)
    & Check("Our own rule", lunch with { TransactionId = "t-3", Channel = TransactionChannel.CardNotPresent, CountryCode = "GB" }, FraudSeverity.Medium);

// A non-zero exit code lets the build notice if the package stops behaving as documented.
return ok ? 0 : 1;

bool Check(string label, Transaction transaction, FraudSeverity expected)
{
    var result = rules.Evaluate(transaction, history: []);
    var reasons = string.Join(" ", result.TriggeredRules.Select(r => r.Reason));
    Console.WriteLine($"{label}: score {result.Score}, severity {result.Severity}. {reasons}");
    return result.Severity == expected;
}

/// <summary>A rule written outside the package.</summary>
internal sealed class CardNotPresentAbroadRule : IFraudRule
{
    public string Code => "CARD_NOT_PRESENT_ABROAD";
    public string Name => "Card not present, abroad";

    public RuleEvaluationResult Evaluate(TransactionEvaluationContext context) =>
        context.Current is { Channel: TransactionChannel.CardNotPresent, CountryCode: not "ZA" }
            ? RuleEvaluationResult.Trigger(Code, Name, 50, "Online card payment from another country.")
            : RuleEvaluationResult.NotTriggered(Code, Name);
}
