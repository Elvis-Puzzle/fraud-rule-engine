using FraudEngine.Domain.Rules;

namespace FraudEngine.Application.Models;

/// <summary>One saved version of the rule settings: what, who, when and why. Never edited after saving.</summary>
public sealed record RuleSettingsVersion(
    int Version, FraudRuleOptions Settings, string Reason, string CreatedBy, DateTimeOffset CreatedAt);
