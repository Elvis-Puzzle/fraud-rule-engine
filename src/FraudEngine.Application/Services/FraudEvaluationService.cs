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

        var context = new TransactionEvaluationContext
        {
            Current = transaction,
            RecentHistory = history
        };

        var triggered = ruleSet.Rules
            .Select(rule => rule.Evaluate(context))
            .Where(result => result.Triggered)
            .ToList();

        if (triggered.Count == 0)
        {
            // Clean transactions still need their snapshot stored: it is both the redelivery marker
            // and part of the account history that later transactions are evaluated against.
            await repository.RecordEvaluationAsync(transaction, fraudCase: null, outboxMessage: null, correlationId, cancellationToken);
            return null;
        }

        var overallScore = Math.Min(100, triggered.Max(r => r.Score) + (triggered.Count - 1) * 5);
        var severity = ToSeverity(overallScore);

        var result = new FraudCaseResult
        {
            Id = Guid.NewGuid(),
            TransactionId = transaction.TransactionId,
            AccountId = transaction.AccountId,
            CustomerId = transaction.CustomerId,
            Amount = transaction.Amount,
            Currency = transaction.Currency,
            Category = transaction.Category,
            Severity = severity,
            OverallScore = overallScore,
            Status = FraudCaseStatus.Open,
            OccurredAt = transaction.OccurredAt,
            EvaluatedAt = DateTimeOffset.UtcNow,
            RuleSettingsVersion = ruleSet.Version,
            TriggeredRules = triggered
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
            result.Id, transaction.TransactionId, transaction.AccountId, triggered.Count, severity, overallScore);

        return result;
    }

    private static FraudSeverity ToSeverity(int score) => score switch
    {
        >= 85 => FraudSeverity.Critical,
        >= 65 => FraudSeverity.High,
        >= 40 => FraudSeverity.Medium,
        > 0 => FraudSeverity.Low,
        _ => FraudSeverity.None
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Transaction {TransactionId} was already processed — treating this as a Kafka redelivery, not re-evaluating.")]
    private partial void LogAlreadyProcessed(string transactionId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Fraud case {FraudCaseId} raised for transaction {TransactionId} on account {AccountId}: {TriggeredRuleCount} rule(s) triggered, severity {Severity}, score {Score}.")]
    private partial void LogFraudCaseRaised(
        Guid fraudCaseId, string transactionId, string accountId, int triggeredRuleCount, FraudSeverity severity, int score);
}
