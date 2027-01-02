using FraudEngine.Application.Abstractions;
using FraudEngine.Application.Models;

namespace FraudEngine.Application.Services;

public sealed partial class MerchantBlacklistService(
    IMerchantBlacklistRepository repository, TimeProvider timeProvider, ILogger<MerchantBlacklistService> logger)
{
    private const int MinimumNameLength = 4;

    public async Task<BlacklistEntry> AddAsync(
        BlacklistKind kind, string value, string reason, string addedBy, CancellationToken cancellationToken)
    {
        // Matching ignores case, so store one form and let the unique index catch duplicates.
        var normalised = value.Trim().ToUpperInvariant();
        if (kind == BlacklistKind.MerchantCategoryCode && !(normalised.Length == 4 && normalised.All(char.IsAsciiDigit)))
        {
            throw new ArgumentException("A merchant category code is exactly four digits.");
        }

        // Names match anywhere in the merchant's name, so "A" would flag almost every transaction.
        if (kind == BlacklistKind.MerchantName && normalised.Length < MinimumNameLength)
        {
            throw new ArgumentException($"A merchant name needs at least {MinimumNameLength} characters.");
        }

        var entry = new BlacklistEntry(Guid.NewGuid(), kind, normalised, reason, addedBy, timeProvider.GetUtcNow());
        if (!await repository.TryAddAsync(entry, cancellationToken))
        {
            throw new ConflictException($"'{normalised}' is already on the blacklist.");
        }

        LogAdded(kind, normalised, addedBy, reason);
        return entry;
    }

    public async Task<bool> RemoveAsync(Guid id, string removedBy, CancellationToken cancellationToken)
    {
        var removed = await repository.RemoveAsync(id, removedBy, timeProvider.GetUtcNow(), cancellationToken);
        if (removed)
        {
            LogRemoved(id, removedBy);
        }

        return removed;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Blacklist: {Kind} '{Value}' added by {AddedBy}: {Reason}")]
    private partial void LogAdded(BlacklistKind kind, string value, string addedBy, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Blacklist: entry {Id} removed by {RemovedBy}")]
    private partial void LogRemoved(Guid id, string removedBy);
}
