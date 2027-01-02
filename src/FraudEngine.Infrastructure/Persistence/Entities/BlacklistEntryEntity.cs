using FraudEngine.Application.Models;

namespace FraudEngine.Infrastructure.Persistence.Entities;

/// <summary>Removed entries stay in the table with who removed them and when.</summary>
public sealed class BlacklistEntryEntity
{
    public Guid Id { get; set; }
    public BlacklistKind Kind { get; set; }
    public required string Value { get; set; }
    public required string Reason { get; set; }
    public required string AddedBy { get; set; }
    public DateTimeOffset AddedAt { get; set; }
    public string? RemovedBy { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }
}
