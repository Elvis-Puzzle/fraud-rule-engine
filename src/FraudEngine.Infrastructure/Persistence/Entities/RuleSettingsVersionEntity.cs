namespace FraudEngine.Infrastructure.Persistence.Entities;

/// <summary>Insert-only. The version number is the primary key, so two writers cannot both save the same one.</summary>
public sealed class RuleSettingsVersionEntity
{
    public int Version { get; set; }

    /// <summary>JSON, so a new rule can bring its own settings without a schema change.</summary>
    public required string Settings { get; set; }

    public required string Reason { get; set; }
    public required string CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
