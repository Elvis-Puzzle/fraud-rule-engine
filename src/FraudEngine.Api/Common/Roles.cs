namespace FraudEngine.Api.Common;

/// <summary>Role names expected in the JWT's `role` claim. Kept as constants so a typo can't silently create a new, unintended role.</summary>
public static class Roles
{
    /// <summary>Allowed to investigate and transition the status of a fraud case.</summary>
    public const string FraudAnalyst = "FraudAnalyst";

    /// <summary>
    /// Allowed to change rule settings and the blacklist. Separate from analysts on purpose: the people
    /// working on cases should not be able to switch off the rule that raised one.
    /// </summary>
    public const string FraudRiskManager = "FraudRiskManager";
}
