using System.Collections.Frozen;

namespace FraudEngine.Domain.Rules;

/// <summary>
/// Uses the fixed rates in configuration. Thresholds are coarse, so an approximate rate is good
/// enough to decide "is this large?". These rates must never be used to move or report money.
/// </summary>
internal sealed class ConfiguredCurrencyConverter(FraudRuleOptions options) : ICurrencyConverter
{
    private readonly FrozenDictionary<string, decimal> _rates =
        options.CurrencyRates.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public string BaseCurrency { get; } = options.BaseCurrency;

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
