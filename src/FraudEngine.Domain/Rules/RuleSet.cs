using Microsoft.Extensions.Options;

namespace FraudEngine.Domain.Rules;

/// <summary>
/// One version of the settings together with the rules built from it. It never changes after creation:
/// new settings produce a new rule set, so a transaction is always judged by exactly one version.
/// </summary>
public sealed record RuleSet(int Version, FraudRuleOptions Settings, IReadOnlyList<IFraudRule> Rules)
{
    /// <summary>To add a rule, write the class and add it to this list.</summary>
    /// <exception cref="ArgumentException">The settings are invalid.</exception>
    public static RuleSet Create(int version, FraudRuleOptions settings)
    {
        var failures = FraudRuleOptionsValidator.Validate(settings);
        if (failures.Count > 0)
        {
            throw new ArgumentException($"Invalid fraud rule settings: {string.Join(" ", failures)}");
        }

        var options = Options.Create(settings);
        var currency = new ConfiguredCurrencyConverter(options);

        return new RuleSet(version, settings,
        [
            new HighValueTransactionRule(options, currency),
            new VelocityRule(options),
            new StructuringRule(options, currency),
            new ImpossibleTravelRule(options),
            new UnusualHourRule(options, currency),
            new NewPayeeLargeTransferRule(options, currency),
            new BlacklistedMerchantRule(options),
            new DuplicateTransactionRule(options),
            new UnsupportedCurrencyRule(currency)
        ]);
    }
}
