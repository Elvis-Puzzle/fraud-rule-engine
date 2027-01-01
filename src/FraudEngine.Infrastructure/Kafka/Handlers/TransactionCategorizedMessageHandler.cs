using System.Text.Json;
using FluentValidation;
using FraudEngine.Application.Contracts;
using FraudEngine.Application.Json;
using FraudEngine.Application.Services;
using FraudEngine.Infrastructure.Kafka.Resilience;

namespace FraudEngine.Infrastructure.Kafka.Handlers;

/// <summary>
/// Handles an incoming categorized transaction: parse, validate, evaluate. It never talks to the
/// broker for outbound events — the fraud-case-raised event is queued in the database inside the
/// evaluation's own commit and published by the outbox relay, so handling cannot fail (or lose
/// the event) because Kafka is momentarily unavailable.
/// </summary>
public sealed partial class TransactionCategorizedMessageHandler(
    IFraudEvaluationService evaluationService,
    IValidator<TransactionCategorizedEvent> validator,
    ILogger<TransactionCategorizedMessageHandler> logger) : IMessageHandler
{
    public string EventType => TransactionCategorizedEvent.EventType;

    public async Task HandleAsync(byte[] payload, string? correlationId, CancellationToken cancellationToken)
    {
        var @event = JsonSerializer.Deserialize<TransactionCategorizedEvent>(payload, JsonSerialiserOptions.Default)
            ?? throw new PoisonMessageException($"Payload for '{EventType}' deserialized to null.");

        await validator.ValidateAndThrowAsync(@event, cancellationToken);

        var transaction = @event.ToTransaction();
        var fraudCase = await evaluationService.EvaluateAsync(transaction, correlationId, cancellationToken);

        if (fraudCase is null)
        {
            LogEvaluatedClean(transaction.TransactionId);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Transaction {TransactionId} evaluated clean.")]
    private partial void LogEvaluatedClean(string transactionId);
}
