using FraudEngine.Domain.Rules;

namespace FraudEngine.Application.Services;

/// <summary>
/// Holds the rule set in use. Replacing it swaps one reference, so readers see either the old set or
/// the new one, never a mixture. Read <see cref="Current"/> once per transaction and keep the result.
/// </summary>
public sealed class ActiveRuleSet
{
    private volatile RuleSet? _current;

    public RuleSet Current => _current ?? throw new InvalidOperationException("The fraud rule settings have not been loaded yet.");

    public void Replace(RuleSet ruleSet) => _current = ruleSet;
}
