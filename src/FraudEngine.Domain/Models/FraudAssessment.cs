namespace FraudEngine.Domain.Models;

/// <summary>What the rules concluded about one transaction.</summary>
/// <param name="Score">0 when nothing triggered, otherwise 1 to 100.</param>
/// <param name="Severity">The band the score falls in.</param>
/// <param name="TriggeredRules">Which rules triggered, and why.</param>
/// <param name="SettingsVersion">The version of the settings that was applied.</param>
public sealed record FraudAssessment(
    int Score, FraudSeverity Severity, IReadOnlyList<RuleEvaluationResult> TriggeredRules, int SettingsVersion)
{
    public bool IsFlagged => TriggeredRules.Count > 0;
}
