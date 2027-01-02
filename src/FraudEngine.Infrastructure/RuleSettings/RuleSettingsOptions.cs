using System.ComponentModel.DataAnnotations;
using FraudEngine.Domain.Rules;

namespace FraudEngine.Infrastructure.RuleSettings;

public sealed class RuleSettingsOptions
{
    public const string SectionName = "RuleSettings";

    /// <summary>How often the worker looks for new settings, so also the longest time a change takes to apply.</summary>
    [Range(1, 3600)]
    public int RefreshIntervalSeconds { get; init; } = 30;

    /// <summary>Saved as version 1 when the database has no settings yet. Ignored afterwards.</summary>
    [Required]
    public FraudRuleOptions Initial { get; init; } = new();
}
