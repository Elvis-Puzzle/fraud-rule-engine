namespace FraudEngine.Application.Models;

public enum BlacklistKind
{
    /// <summary>A four-digit merchant category code. Matches exactly.</summary>
    MerchantCategoryCode,

    /// <summary>Matches any merchant whose name contains this text.</summary>
    MerchantName
}

public sealed record BlacklistEntry(
    Guid Id, BlacklistKind Kind, string Value, string Reason, string AddedBy, DateTimeOffset AddedAt);
