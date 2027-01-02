using FraudEngine.Domain.Models;

namespace FraudEngine.Domain.Rules;

/// <summary>Flags larger transactions occurring during a configured overnight window, in local time.</summary>
internal sealed class UnusualHourRule(FraudRuleOptions options, ICurrencyConverter currencyConverter) : IFraudRule
{
    private readonly FraudRuleOptions _options = options;
    private readonly TimeZoneInfo _timeZone = TimeZoneInfo.FindSystemTimeZoneById(options.UnusualHourTimeZone);

    public string Code => "UNUSUAL_HOUR";
    public string Name => "Unusual Hour Transaction";

    public RuleEvaluationResult Evaluate(TransactionEvaluationContext context)
    {
        var current = context.Current;
        var localTime = TimeZoneInfo.ConvertTime(current.OccurredAt, _timeZone);
        var hour = localTime.Hour;
        var withinWindow = _options.UnusualHourStart <= _options.UnusualHourEnd
            ? hour >= _options.UnusualHourStart && hour < _options.UnusualHourEnd
            : hour >= _options.UnusualHourStart || hour < _options.UnusualHourEnd;

        if (!withinWindow
            || !currencyConverter.TryConvertToBase(current.Amount, current.Currency, out var amount)
            || amount < _options.UnusualHourAmountThreshold)
        {
            return RuleEvaluationResult.NotTriggered(Code, Name);
        }

        return RuleEvaluationResult.Trigger(Code, Name, 55,
            $"Transaction of {current.Amount:N2} {current.Currency} ({amount:N2} {currencyConverter.BaseCurrency}) occurred at {localTime:HH:mm} {_options.UnusualHourTimeZone} time, inside the unusual-hour window.");
    }
}
