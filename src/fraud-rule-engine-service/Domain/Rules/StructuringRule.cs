using fraud_rule_engine_service.Domain.Models;
using Microsoft.Extensions.Options;

namespace fraud_rule_engine_service.Domain.Rules;

/// <summary>
/// Classic "smurfing" pattern: several transactions individually below the sub-threshold, whose
/// sum within a window crosses the aggregate threshold — a common way to avoid single-transaction
/// monitoring.
/// </summary>
public sealed class StructuringRule(IOptions<FraudRuleOptions> options, ICurrencyConverter currencyConverter) : IFraudRule
{
    private readonly FraudRuleOptions _options = options.Value;

    public string Code => "STRUCTURING";
    public string Name => "Potential Structuring";

    public RuleEvaluationResult Evaluate(TransactionEvaluationContext context)
    {
        var current = context.Current;
        if (!currencyConverter.TryConvertToBase(current.Amount, current.Currency, out var currentAmount)
            || currentAmount >= _options.StructuringSubThreshold)
        {
            return RuleEvaluationResult.NotTriggered(Code, Name);
        }

        var windowStart = current.OccurredAt.AddMinutes(-_options.StructuringWindowMinutes);
        var earlierCount = 0;
        var total = currentAmount;
        foreach (var earlier in context.RecentHistory)
        {
            if (earlier.AccountId == current.AccountId
                && earlier.OccurredAt >= windowStart
                && currencyConverter.TryConvertToBase(earlier.Amount, earlier.Currency, out var earlierAmount)
                && earlierAmount < _options.StructuringSubThreshold)
            {
                earlierCount++;
                total += earlierAmount;
            }
        }

        if (total < _options.StructuringAggregateThreshold)
        {
            return RuleEvaluationResult.NotTriggered(Code, Name);
        }

        var score = Math.Min(95, 65 + earlierCount * 5);
        return RuleEvaluationResult.Trigger(Code, Name, score,
            $"{earlierCount + 1} sub-threshold transactions on account {current.AccountId} totalling {total:N2} {currencyConverter.BaseCurrency} within {_options.StructuringWindowMinutes} minutes (aggregate limit {_options.StructuringAggregateThreshold:N2}).");
    }
}
