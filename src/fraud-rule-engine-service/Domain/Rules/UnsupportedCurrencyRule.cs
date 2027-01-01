using fraud_rule_engine_service.Domain.Models;

namespace fraud_rule_engine_service.Domain.Rules;

/// <summary>
/// Flags a transaction whose currency has no configured rate. The amount-based rules cannot judge it,
/// and saying nothing would let it pass as clean, so it is raised for manual review instead.
/// </summary>
public sealed class UnsupportedCurrencyRule(ICurrencyConverter currencyConverter) : IFraudRule
{
    public string Code => "UNSUPPORTED_CURRENCY";
    public string Name => "Unsupported Currency";

    public RuleEvaluationResult Evaluate(TransactionEvaluationContext context)
    {
        var current = context.Current;
        if (currencyConverter.TryConvertToBase(current.Amount, current.Currency, out _))
        {
            return RuleEvaluationResult.NotTriggered(Code, Name);
        }

        return RuleEvaluationResult.Trigger(Code, Name, 40,
            $"No exchange rate is configured for {current.Currency}, so the amount-based rules could not assess {current.Amount:N2} {current.Currency}.");
    }
}
