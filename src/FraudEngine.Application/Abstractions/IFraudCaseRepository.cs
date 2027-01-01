using FraudEngine.Application.Models;
using FraudEngine.Domain.Models;

namespace FraudEngine.Application.Abstractions;

/// <summary>Write-side repository, backed by the read/write connection. Used only by the ingestion (Kafka) path.</summary>
public interface IFraudCaseRepository
{
    /// <summary>
    /// True if this transaction has already been recorded — i.e. this call is a Kafka redelivery
    /// of a message that was already fully processed, not a genuinely new transaction.
    /// </summary>
    Task<bool> TransactionAlreadyProcessedAsync(string transactionId, CancellationToken cancellationToken);

    /// <summary>
    /// Durably records the outcome of evaluating one transaction: the transaction snapshot and,
    /// when rules triggered, its fraud case AND the event announcing it — in a SINGLE database
    /// transaction. Either everything is stored or nothing is, so a failure part-way can never
    /// leave a transaction marked "processed" without the fraud case it should have raised, nor a
    /// case whose event was never queued (the transactional outbox).
    /// </summary>
    /// <param name="fraudCase">The case to store alongside the snapshot, or null if the transaction evaluated clean.</param>
    /// <param name="outboxMessage">The event to publish for the case; null when there is no case.</param>
    Task RecordEvaluationAsync(
        Transaction transaction,
        FraudCaseResult? fraudCase,
        OutboxMessage? outboxMessage,
        string? correlationId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<Transaction>> GetRecentHistoryAsync(string accountId, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>The fraud case previously raised for this transaction, if any — used to answer a redelivery without re-evaluating.</summary>
    Task<FraudCaseResult?> GetExistingFraudCaseAsync(string transactionId, CancellationToken cancellationToken);

    Task<bool> UpdateStatusAsync(Guid id, FraudCaseStatus status, CancellationToken cancellationToken);
}
