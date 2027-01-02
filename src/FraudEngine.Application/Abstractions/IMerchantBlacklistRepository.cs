using FraudEngine.Application.Models;

namespace FraudEngine.Application.Abstractions;

public interface IMerchantBlacklistRepository
{
    Task<IReadOnlyList<BlacklistEntry>> GetAllActiveAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<BlacklistEntry>> SearchAsync(string? text, int limit, CancellationToken cancellationToken);

    /// <summary>Returns false if the same value is already on the blacklist.</summary>
    Task<bool> TryAddAsync(BlacklistEntry entry, CancellationToken cancellationToken);

    /// <summary>Marks the entry as removed but keeps it for the audit trail. Returns false if it is not active.</summary>
    Task<bool> RemoveAsync(Guid id, string removedBy, DateTimeOffset removedAt, CancellationToken cancellationToken);
}
