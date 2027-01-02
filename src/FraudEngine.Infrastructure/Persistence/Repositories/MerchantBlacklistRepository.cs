using FraudEngine.Application.Abstractions;
using FraudEngine.Application.Models;
using FraudEngine.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace FraudEngine.Infrastructure.Persistence.Repositories;

public sealed class MerchantBlacklistRepository(ApplicationReadWriteContext writeContext, ApplicationReadOnlyContext readContext)
    : IMerchantBlacklistRepository
{
    public async Task<IReadOnlyList<BlacklistEntry>> GetAllActiveAsync(CancellationToken cancellationToken) =>
        await Active().Select(e => new BlacklistEntry(e.Id, e.Kind, e.Value, e.Reason, e.AddedBy, e.AddedAt)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<BlacklistEntry>> SearchAsync(string? text, int limit, CancellationToken cancellationToken)
    {
        var query = Active();
        if (!string.IsNullOrWhiteSpace(text))
        {
            var normalised = text.Trim().ToUpperInvariant();
            query = query.Where(e => e.Value.Contains(normalised));
        }

        return await query.OrderBy(e => e.Value).Take(limit)
            .Select(e => new BlacklistEntry(e.Id, e.Kind, e.Value, e.Reason, e.AddedBy, e.AddedAt))
            .ToListAsync(cancellationToken);
    }

    public Task<bool> TryAddAsync(BlacklistEntry entry, CancellationToken cancellationToken)
    {
        writeContext.MerchantBlacklist.Add(new BlacklistEntryEntity
        {
            Id = entry.Id,
            Kind = entry.Kind,
            Value = entry.Value,
            Reason = entry.Reason,
            AddedBy = entry.AddedBy,
            AddedAt = entry.AddedAt
        });
        return writeContext.TrySaveUniqueAsync(cancellationToken);
    }

    public async Task<bool> RemoveAsync(Guid id, string removedBy, DateTimeOffset removedAt, CancellationToken cancellationToken) =>
        await writeContext.MerchantBlacklist
            .Where(e => e.Id == id && e.RemovedAt == null)
            .ExecuteUpdateAsync(
                update => update.SetProperty(e => e.RemovedBy, removedBy).SetProperty(e => e.RemovedAt, removedAt),
                cancellationToken) == 1;

    private IQueryable<BlacklistEntryEntity> Active() => readContext.MerchantBlacklist.Where(e => e.RemovedAt == null);
}
