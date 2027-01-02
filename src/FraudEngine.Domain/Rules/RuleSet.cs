using FraudEngine.Domain.Models;

namespace FraudEngine.Domain.Rules;

/// <summary>
/// The entry point: one version of the settings together with the rules built from it. New settings need
/// a new rule set, so a transaction is always judged by exactly one version. Safe to use from many threads.
/// </summary>
public sealed class RuleSet
{
    private const int ExtraRuleBonus = 5;
    private const int MaxScore = 100;

    internal RuleSet(int version, FraudRuleOptions settings, IReadOnlyList<IFraudRule> rules)
    {
        Version = version;
        Settings = settings;
        Rules = rules;
    }

    public int Version { get; }

    public FraudRuleOptions Settings { get; }

    public IReadOnlyList<IFraudRule> Rules { get; }

    /// <summary>Builds the built-in rules, plus any of your own.</summary>
    /// <param name="version">Your own number for these settings; it is returned with every assessment.</param>
    /// <param name="settings">Limits and lists. Do not change them after this call.</param>
    /// <param name="additionalRules">Your rules. They receive the same currency converter as the built-in ones.</param>
    /// <exception cref="ArgumentException">The settings are invalid, or two rules share a code.</exception>
    public static RuleSet Create(
        int version, FraudRuleOptions settings, Func<ICurrencyConverter, IEnumerable<IFraudRule>>? additionalRules = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var failures = FraudRuleOptionsValidator.Validate(settings);
        if (failures.Count > 0)
        {
            throw new ArgumentException($"Invalid fraud rule settings: {string.Join(" ", failures)}");
        }

        var currency = new ConfiguredCurrencyConverter(settings);
        IReadOnlyList<IFraudRule> rules =
        [
            new HighValueTransactionRule(settings, currency),
            new VelocityRule(settings),
            new StructuringRule(settings, currency),
            new ImpossibleTravelRule(settings),
            new UnusualHourRule(settings, currency),
            new NewPayeeLargeTransferRule(settings, currency),
            new BlacklistedMerchantRule(settings),
            new DuplicateTransactionRule(settings),
            new UnsupportedCurrencyRule(currency),
            .. additionalRules?.Invoke(currency) ?? []
        ];

        // A case is traced to its rules by code, so two rules with one code would be indistinguishable.
        var repeated = rules.GroupBy(rule => rule.Code, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1);
        return repeated is null
            ? new RuleSet(version, settings, rules)
            : throw new ArgumentException($"More than one rule has the code '{repeated.Key}'.");
    }

    /// <summary>Runs every rule and combines the results.</summary>
    /// <param name="current">The transaction to judge.</param>
    /// <param name="history">
    /// Earlier transactions, going back at least <see cref="FraudRuleOptions.HistoryLookbackMinutes"/>.
    /// Other accounts and <paramref name="current"/> itself are ignored.
    /// </param>
    public FraudAssessment Evaluate(Transaction current, IReadOnlyList<Transaction> history)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(history);

        var context = new TransactionEvaluationContext
        {
            Current = current,
            RecentHistory = [.. history.Where(t => t.AccountId == current.AccountId && t.TransactionId != current.TransactionId)]
        };

        var triggered = Rules.Select(rule => rule.Evaluate(context)).Where(result => result.Triggered).ToList();
        var invalid = triggered.FirstOrDefault(result => result.Score is < 1 or > MaxScore);
        if (invalid is not null)
        {
            throw new InvalidOperationException(
                $"Rule '{invalid.RuleCode}' returned score {invalid.Score}; a triggered rule must score 1 to {MaxScore}.");
        }

        // The strongest signal sets the score, and every other rule that agrees adds a little.
        var score = triggered.Count == 0
            ? 0
            : Math.Min(MaxScore, triggered.Max(result => result.Score) + (triggered.Count - 1) * ExtraRuleBonus);

        return new FraudAssessment(score, ToSeverity(score), triggered, Version);
    }

    private static FraudSeverity ToSeverity(int score) => score switch
    {
        >= 85 => FraudSeverity.Critical,
        >= 65 => FraudSeverity.High,
        >= 40 => FraudSeverity.Medium,
        > 0 => FraudSeverity.Low,
        _ => FraudSeverity.None
    };
}
