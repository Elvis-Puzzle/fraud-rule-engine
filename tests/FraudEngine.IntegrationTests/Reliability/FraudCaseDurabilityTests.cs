using FraudEngine.Application.Abstractions;
using FraudEngine.Application.Contracts;
using FraudEngine.Application.Models;
using FraudEngine.Application.Services;
using FraudEngine.Domain.Models;
using FraudEngine.Domain.Rules;
using FraudEngine.Infrastructure.Persistence.Repositories;
using FraudEngine.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace FraudEngine.IntegrationTests.Reliability;

/// <summary>
/// Guards against the "lost fraud case" defect.
///
/// Evaluating a transaction used to be two independent database commits: first the transaction
/// snapshot was recorded, then — in a second commit — the fraud case was saved. If the second
/// commit failed (a dropped connection, a failover, a timeout) the snapshot was already durable,
/// so when Kafka redelivered the message the service saw "already processed", looked for an
/// existing case, found none, and returned "clean". A genuinely fraudulent transaction was
/// silently let through, and nothing was logged about it.
///
/// Both tests run against a real Postgres instance (Testcontainers), not an in-memory provider.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class FraudCaseDurabilityTests(PostgresFixture fixture)
{
    private static Transaction HighValueTransaction(string transactionId, decimal amount = 120_000m) => new()
    {
        TransactionId = transactionId,
        AccountId = $"acc-{Guid.NewGuid()}",
        CustomerId = "cust-1",
        Amount = amount, // default is well above the 50,000 high-value threshold
        Currency = "ZAR",
        Category = "transfer",
        Channel = TransactionChannel.Eft,
        CountryCode = "ZA",
        OccurredAt = DateTimeOffset.UtcNow
    };

    private static FraudEvaluationService CreateService(IFraudCaseRepository repository)
    {
        var options = Options.Create(new FraudRuleOptions());
        return new FraudEvaluationService(
            [new HighValueTransactionRule(options, new ConfiguredCurrencyConverter(options))],
            repository,
            options,
            NullLogger<FraudEvaluationService>.Instance);
    }

    /// <summary>
    /// The original bug, end to end: the evaluation's commit fails once, Kafka redelivers the
    /// message, and the fraud case MUST still be raised. Before the fix this returned "clean".
    /// </summary>
    [Fact]
    public async Task TransientFailureDuringEvaluation_ThenRedelivery_StillRaisesTheFraudCase()
    {
        var transaction = HighValueTransaction($"txn-{Guid.NewGuid()}");

        await using (var firstContext = fixture.CreateReadWriteContext())
        {
            var flaky = new FailOnceOnRecordRepository(new FraudCaseRepository(firstContext));
            await Should.ThrowAsync<TimeoutException>(
                () => CreateService(flaky).EvaluateAsync(transaction, "corr-1", CancellationToken.None));
        }

        FraudCaseResult? redeliveryResult;
        await using (var secondContext = fixture.CreateReadWriteContext())
        {
            redeliveryResult = await CreateService(new FraudCaseRepository(secondContext))
                .EvaluateAsync(transaction, "corr-1", CancellationToken.None);
        }

        redeliveryResult.ShouldNotBeNull("a fraudulent transaction was silently treated as clean after a retry");

        await using var verifyContext = fixture.CreateReadOnlyContext();
        var stored = await new FraudCaseQueryRepository(verifyContext)
            .GetByTransactionIdAsync(transaction.TransactionId, CancellationToken.None);
        stored.Count.ShouldBe(1, "exactly one fraud case must be stored for the transaction");
    }

    /// <summary>
    /// The guarantee itself, proven with a REAL database failure inside the transaction: the case
    /// row is made to violate a column constraint (amount overflows numeric(18,2)) while the
    /// snapshot row is valid. If the two were separate commits the snapshot would survive; because
    /// they are one transaction, Postgres rolls the snapshot back too.
    /// </summary>
    [Fact]
    public async Task WhenTheCaseInsertFailsInsideTheDatabase_TheSnapshotIsRolledBackToo()
    {
        var transaction = HighValueTransaction($"txn-{Guid.NewGuid()}", amount: 120_000m);
        var poisonedCase = new FraudCaseResult
        {
            Id = Guid.NewGuid(),
            TransactionId = transaction.TransactionId,
            AccountId = transaction.AccountId,
            CustomerId = transaction.CustomerId,
            Amount = 99_999_999_999_999_999m, // 17 integer digits: overflows numeric(18,2)
            Currency = "ZAR",
            Category = "transfer",
            Severity = FraudSeverity.High,
            OverallScore = 70,
            Status = FraudCaseStatus.Open,
            OccurredAt = transaction.OccurredAt,
            EvaluatedAt = DateTimeOffset.UtcNow,
            TriggeredRules = [RuleEvaluationResult.Trigger("HIGH_VALUE", "High Value", 70, "x")]
        };

        await using (var writeContext = fixture.CreateReadWriteContext())
        {
            await Should.ThrowAsync<DbUpdateException>(() => new FraudCaseRepository(writeContext)
                .RecordEvaluationAsync(transaction, poisonedCase, QueuedEvent(poisonedCase), "corr-1", CancellationToken.None));
        }

        await using var checkContext = fixture.CreateReadWriteContext();
        (await new FraudCaseRepository(checkContext)
            .TransactionAlreadyProcessedAsync(transaction.TransactionId, CancellationToken.None))
            .ShouldBeFalse("the snapshot must roll back with the failed case insert — otherwise a retry would think it was already processed");

        // The queued event is part of the same transaction: no case, so no orphan event either.
        (await checkContext.OutboxMessages.AnyAsync(m => m.MessageKey == transaction.AccountId))
            .ShouldBeFalse("the outbox row must roll back with the failed case insert");
    }

    /// <summary>
    /// Defence in depth: the application checks for redelivery, but the database itself must also
    /// refuse a second case for the same transaction (e.g. two instances racing past the check).
    /// </summary>
    [Fact]
    public async Task TheDatabaseRefusesASecondFraudCaseForTheSameTransaction()
    {
        var transaction = HighValueTransaction($"txn-{Guid.NewGuid()}");
        FraudCaseResult NewCase() => new()
        {
            Id = Guid.NewGuid(),
            TransactionId = transaction.TransactionId,
            AccountId = transaction.AccountId,
            CustomerId = transaction.CustomerId,
            Amount = transaction.Amount,
            Currency = "ZAR",
            Category = "transfer",
            Severity = FraudSeverity.High,
            OverallScore = 70,
            Status = FraudCaseStatus.Open,
            OccurredAt = transaction.OccurredAt,
            EvaluatedAt = DateTimeOffset.UtcNow,
            TriggeredRules = [RuleEvaluationResult.Trigger("HIGH_VALUE", "High Value", 70, "x")]
        };

        await using var firstContext = fixture.CreateReadWriteContext();
        var first = NewCase();
        await new FraudCaseRepository(firstContext)
            .RecordEvaluationAsync(transaction, first, QueuedEvent(first), "corr-1", CancellationToken.None);

        // A racing instance that got past the application-level check: different snapshot id, same transaction id.
        await using var secondContext = fixture.CreateReadWriteContext();
        var second = NewCase();
        await Should.ThrowAsync<DbUpdateException>(() => new FraudCaseRepository(secondContext)
            .RecordEvaluationAsync(transaction, second, QueuedEvent(second), "corr-1", CancellationToken.None));
    }

    private static OutboxMessage QueuedEvent(FraudCaseResult fraudCase) =>
        new(FraudCaseRaisedEvent.EventType, fraudCase.AccountId, [1, 2, 3], "corr-1");

    /// <summary>Throws on the first <see cref="RecordEvaluationAsync"/>, like a connection dropped at commit time.</summary>
    private sealed class FailOnceOnRecordRepository(IFraudCaseRepository inner) : IFraudCaseRepository
    {
        private bool _hasFailed;

        public Task<bool> TransactionAlreadyProcessedAsync(string transactionId, CancellationToken cancellationToken) =>
            inner.TransactionAlreadyProcessedAsync(transactionId, cancellationToken);

        public Task RecordEvaluationAsync(
            Transaction transaction, FraudCaseResult? fraudCase, OutboxMessage? outboxMessage, string? correlationId, CancellationToken cancellationToken)
        {
            if (_hasFailed)
            {
                return inner.RecordEvaluationAsync(transaction, fraudCase, outboxMessage, correlationId, cancellationToken);
            }

            _hasFailed = true;
            throw new TimeoutException("Simulated transient database failure while committing the evaluation.");
        }

        public Task<IReadOnlyList<Transaction>> GetRecentHistoryAsync(
            string accountId, DateTimeOffset since, CancellationToken cancellationToken) =>
            inner.GetRecentHistoryAsync(accountId, since, cancellationToken);

        public Task<FraudCaseResult?> GetExistingFraudCaseAsync(string transactionId, CancellationToken cancellationToken) =>
            inner.GetExistingFraudCaseAsync(transactionId, cancellationToken);

        public Task<bool> UpdateStatusAsync(Guid id, FraudCaseStatus status, CancellationToken cancellationToken) =>
            inner.UpdateStatusAsync(id, status, cancellationToken);
    }
}
