using System.Security.Claims;

namespace FraudEngine.Api.Common;

public static class ClaimsPrincipalExtensions
{
    /// <summary>Who to record in the audit trail. A change that cannot be traced to someone is refused.</summary>
    public static string AuditName(this ClaimsPrincipal user) =>
        user.Identity?.Name
        ?? user.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new ArgumentException("The token does not say who you are, so the change cannot be recorded.");
}
