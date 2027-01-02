using FraudEngine.Domain.Models;

namespace FraudEngine.Domain.Rules;

/// <summary>Flags transactions against a merchant or merchant category code on the configured blacklist.</summary>
internal sealed class BlacklistedMerchantRule(FraudRuleOptions options) : IFraudRule
{
    private readonly FraudRuleOptions _options = options;

    public string Code => "BLACKLISTED_MERCHANT";
    public string Name => "Blacklisted Merchant";

    public RuleEvaluationResult Evaluate(TransactionEvaluationContext context)
    {
        var current = context.Current;

        var mccHit = current.MerchantCategoryCode is not null
            && _options.BlacklistedMerchantCategoryCodes.Contains(current.MerchantCategoryCode, StringComparer.OrdinalIgnoreCase);
        var nameHit = current.MerchantName is not null
            && _options.BlacklistedMerchantNames.Any(n => current.MerchantName.Contains(n, StringComparison.OrdinalIgnoreCase));

        if (!mccHit && !nameHit)
        {
            return RuleEvaluationResult.NotTriggered(Code, Name);
        }

        return RuleEvaluationResult.Trigger(Code, Name, 80,
            $"Merchant '{current.MerchantName}' (MCC {current.MerchantCategoryCode}) matches the blacklist.");
    }
}
