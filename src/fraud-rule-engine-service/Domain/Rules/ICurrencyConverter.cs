namespace fraud_rule_engine_service.Domain.Rules;

/// <summary>
/// Converts amounts to the one currency every threshold is expressed in. Rules depend on this
/// interface, so a live rate source can replace the configured rates without touching a rule.
/// </summary>
public interface ICurrencyConverter
{
    string BaseCurrency { get; }

    /// <summary>
    /// Returns false when there is no rate for the currency. Callers must not fall back to the raw
    /// amount; <see cref="UnsupportedCurrencyRule"/> makes sure such a transaction is still reviewed.
    /// </summary>
    bool TryConvertToBase(decimal amount, string currency, out decimal baseAmount);
}
