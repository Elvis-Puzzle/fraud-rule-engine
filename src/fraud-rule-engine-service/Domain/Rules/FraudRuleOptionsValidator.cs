using Microsoft.Extensions.Options;

namespace fraud_rule_engine_service.Domain.Rules;

/// <summary>
/// Catches nonsensical relationships between two settings that [Range] can't (e.g. a structuring
/// sub-threshold configured above the aggregate threshold). Wired into ValidateOnStart() alongside
/// DataAnnotations validation.
/// </summary>
public sealed class FraudRuleOptionsValidator : IValidateOptions<FraudRuleOptions>
{
    public ValidateOptionsResult Validate(string? name, FraudRuleOptions options)
    {
        var failures = new List<string>();

        if (options.StructuringSubThreshold >= options.StructuringAggregateThreshold)
        {
            failures.Add(
                $"{nameof(FraudRuleOptions.StructuringSubThreshold)} ({options.StructuringSubThreshold}) must be less than " +
                $"{nameof(FraudRuleOptions.StructuringAggregateThreshold)} ({options.StructuringAggregateThreshold}) — otherwise a single " +
                "sub-threshold transaction could already exceed the aggregate, or the rule could never accumulate correctly.");
        }

        if (options.UnusualHourStart == options.UnusualHourEnd)
        {
            failures.Add(
                $"{nameof(FraudRuleOptions.UnusualHourStart)} and {nameof(FraudRuleOptions.UnusualHourEnd)} are both " +
                $"{options.UnusualHourStart} — that describes either a zero-length or a full 24-hour window, neither of which is a valid 'unusual hour' range.");
        }

        if (!TimeZoneInfo.TryFindSystemTimeZoneById(options.UnusualHourTimeZone, out _))
        {
            failures.Add($"{nameof(FraudRuleOptions.UnusualHourTimeZone)} '{options.UnusualHourTimeZone}' is not a known time zone.");
        }

        foreach (var (currency, rate) in options.CurrencyRates)
        {
            if (rate <= 0)
            {
                failures.Add($"{nameof(FraudRuleOptions.CurrencyRates)}:{currency} ({rate}) must be greater than zero.");
            }

            if (string.Equals(currency, options.BaseCurrency, StringComparison.OrdinalIgnoreCase))
            {
                failures.Add($"{nameof(FraudRuleOptions.CurrencyRates)} must not contain the base currency {options.BaseCurrency}; its rate is always 1.");
            }
        }

        // History is only loaded this far back, so a longer rule window would silently see part of its data.
        var longestWindow = new[]
        {
            options.VelocityWindowMinutes, options.StructuringWindowMinutes,
            options.ImpossibleTravelWindowMinutes, options.DuplicateWindowMinutes
        }.Max();
        if (options.HistoryLookbackMinutes < longestWindow)
        {
            failures.Add(
                $"{nameof(FraudRuleOptions.HistoryLookbackMinutes)} ({options.HistoryLookbackMinutes}) must cover the longest rule window ({longestWindow} minutes).");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
