using FraudEngine.Application.Abstractions;
using FraudEngine.Application.Models;
using FraudEngine.Domain.Models;
using FraudEngine.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace FraudEngine.Infrastructure.Persistence.Repositories;

public sealed class FraudCaseRepository(ApplicationReadWriteContext context) : IFraudCaseRepository
{
    public Task<bool> TransactionAlreadyProcessedAsync(string transactionId, CancellationToken cancellationToken) =>
        context.TransactionSnapshots.AnyAsync(t => t.TransactionId == transactionId, cancellationToken);

    public async Task<FraudCaseResult?> GetExistingFraudCaseAsync(string transactionId, CancellationToken cancellationToken)
    {
        var entity = await context.FraudCases
            .Include(f => f.TriggeredRules)
            .FirstOrDefaultAsync(f => f.TransactionId == transactionId, cancellationToken);

        return entity?.ToDomain();
    }

    public async Task RecordEvaluationAsync(
        Transaction transaction,
        FraudCaseResult? fraudCase,
        OutboxMessage? outboxMessage,
        string? correlationId,
        CancellationToken cancellationToken)
    {
        // Both entities are tracked by the same DbContext and flushed by ONE SaveChangesAsync, which
        // EF Core executes inside a single database transaction — that is the atomicity guarantee.
        context.TransactionSnapshots.Add(transaction.ToSnapshotEntity());

        if (fraudCase is not null)
        {
            context.FraudCases.Add(ToEntity(fraudCase, correlationId));
        }

        if (outboxMessage is not null)
        {
            context.OutboxMessages.Add(new OutboxMessageEntity
            {
                Id = Guid.NewGuid(),
                EventType = outboxMessage.EventType,
                MessageKey = outboxMessage.Key,
                Payload = outboxMessage.Payload,
                CorrelationId = outboxMessage.CorrelationId
            });
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Transaction>> GetRecentHistoryAsync(
        string accountId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var entities = await context.TransactionSnapshots
            .Where(t => t.AccountId == accountId && t.OccurredAt >= since)
            .OrderByDescending(t => t.OccurredAt)
            .ToListAsync(cancellationToken);

        return entities.Select(e => e.ToDomain()).ToList();
    }

    private static FraudCaseEntity ToEntity(FraudCaseResult result, string? correlationId) => new()
    {
        Id = result.Id,
        TransactionId = result.TransactionId,
        AccountId = result.AccountId,
        CustomerId = result.CustomerId,
        Amount = result.Amount,
        Currency = result.Currency,
        Category = result.Category,
        Severity = result.Severity,
        OverallScore = result.OverallScore,
        Status = FraudCaseStatus.Open,
        CorrelationId = correlationId,
        OccurredAt = result.OccurredAt,
        EvaluatedAt = result.EvaluatedAt,
        RuleSettingsVersion = result.RuleSettingsVersion,
        TriggeredRules = result.TriggeredRules.Select(r => new FraudCaseTriggeredRuleEntity
        {
            Id = Guid.NewGuid(),
            FraudCaseId = result.Id,
            RuleCode = r.RuleCode,
            RuleName = r.RuleName,
            Score = r.Score,
            Reason = r.Reason ?? string.Empty
        }).ToList()
    };

    public async Task<bool> UpdateStatusAsync(Guid id, FraudCaseStatus status, CancellationToken cancellationToken)
    {
        var entity = await context.FraudCases.FirstOrDefaultAsync(f => f.Id == id, cancellationToken);
        if (entity is null)
        {
            return false;
        }

        entity.Status = status;
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }
}
