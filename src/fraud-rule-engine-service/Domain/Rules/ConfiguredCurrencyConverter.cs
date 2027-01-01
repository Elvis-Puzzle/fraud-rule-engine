using System.Collections.Frozen;
using Microsoft.Extensions.Options;

namespace fraud_rule_engine_service.Domain.Rules;

/// <summary>
/// Uses the fixed rates in configuration. Thresholds are coarse, so an approximate rate is good
/// enough to decide "is this large?". These rates must never be used to move or report money.
/// </summary>
public sealed class ConfiguredCurrencyConverter(IOptions<FraudRuleOptions> options) : ICurrencyConverter
{
    private readonly FrozenDictionary<string, decimal> _rates =
        options.Value.CurrencyRates.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public string BaseCurrency { get; } = options.Value.BaseCurrency;

    public bool TryConvertToBase(decimal amount, string currency, out decimal baseAmount)
    {
        if (string.Equals(currency, BaseCurrency, StringComparison.OrdinalIgnoreCase))
        {
            baseAmount = amount;
            return true;
        }

        if (_rates.TryGetValue(currency, out var rate))
        {
            baseAmount = amount * rate;
            return true;
        }

        baseAmount = 0;
        return false;
    }
}
