using System.Text.Json;
using FraudEngine.Application.Abstractions;
using FraudEngine.Application.Contracts;
using FraudEngine.Application.Json;
using FraudEngine.Application.Models;
using FraudEngine.Domain.Models;

namespace FraudEngine.Application.Services;

public sealed partial class FraudEvaluationService(
    ActiveRuleSet activeRuleSet,
    IFraudCaseRepository repository,
    ILogger<FraudEvaluationService> logger) : IFraudEvaluationService
{
    public async Task<FraudCaseResult?> EvaluateAsync(
        Transaction transaction, string? correlationId, CancellationToken cancellationToken)
    {
        // Kafka is at-least-once, so a redelivered transaction would otherwise hit the unique
        // index in RecordEvaluationAsync and get wrongly routed to the DLQ.
        if (await repository.TransactionAlreadyProcessedAsync(transaction.TransactionId, cancellationToken))
        {
            LogAlreadyProcessed(transaction.TransactionId);
            return await repository.GetExistingFraudCaseAsync(transaction.TransactionId, cancellationToken);
        }

        // Read once: a settings change halfway through must not affect this transaction.
        var ruleSet = activeRuleSet.Current;

        var since = transaction.OccurredAt.AddMinutes(-ruleSet.Settings.HistoryLookbackMinutes);
        var history = await repository.GetRecentHistoryAsync(transaction.AccountId, since, cancellationToken);

        var assessment = ruleSet.Evaluate(transaction, history);

        if (!assessment.IsFlagged)
        {
            // Clean transactions still need their snapshot stored: it is both the redelivery marker
            // and part of the account history that later transactions are evaluated against.
            await repository.RecordEvaluationAsync(transaction, fraudCase: null, outboxMessage: null, correlationId, cancellationToken);
            return null;
        }

        var result = new FraudCaseResult
        {
            Id = Guid.NewGuid(),
            TransactionId = transaction.TransactionId,
            AccountId = transaction.AccountId,
            CustomerId = transaction.CustomerId,
            Amount = transaction.Amount,
            Currency = transaction.Currency,
            Category = transaction.Category,
            Severity = assessment.Severity,
            OverallScore = assessment.Score,
            Status = FraudCaseStatus.Open,
            OccurredAt = transaction.OccurredAt,
            EvaluatedAt = DateTimeOffset.UtcNow,
            RuleSettingsVersion = assessment.SettingsVersion,
            TriggeredRules = assessment.TriggeredRules
        };

        // One atomic commit: snapshot + case + the event announcing it (transactional outbox). The
        // relay publishes the event afterwards, so a broker outage can never fail or lose it. The
        // snapshot is only written after evaluation so a transaction never counts towards its own history.
        var outboxMessage = new OutboxMessage(
            FraudCaseRaisedEvent.EventType,
            result.AccountId,
            JsonSerializer.SerializeToUtf8Bytes(FraudCaseRaisedEvent.From(result), JsonSerialiserOptions.Default),
            correlationId);

        await repository.RecordEvaluationAsync(transaction, result, outboxMessage, correlationId, cancellationToken);

        LogFraudCaseRaised(
            result.Id, transaction.TransactionId, transaction.AccountId, assessment.TriggeredRules.Count, assessment.Severity, assessment.Score);

        return result;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Transaction {TransactionId} was already processed — treating this as a Kafka redelivery, not re-evaluating.")]
    private partial void LogAlreadyProcessed(string transactionId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Fraud case {FraudCaseId} raised for transaction {TransactionId} on account {AccountId}: {TriggeredRuleCount} rule(s) triggered, severity {Severity}, score {Score}.")]
    private partial void LogFraudCaseRaised(
        Guid fraudCaseId, string transactionId, string accountId, int triggeredRuleCount, FraudSeverity severity, int score);
}
