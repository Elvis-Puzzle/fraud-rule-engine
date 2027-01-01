using System.Text.Json;
using fraud_rule_engine_service.Common.Json;
using fraud_rule_engine_service.Contracts.Events;
using fraud_rule_engine_service.Kafka.Resilience;
using fraud_rule_engine_service.Service;
using FluentValidation;

namespace fraud_rule_engine_service.Kafka.Handlers;

/// <summary>
/// Handles an incoming categorized transaction: parse, validate, evaluate. It never talks to the
/// broker for outbound events — the fraud-case-raised event is queued in the database inside the
/// evaluation's own commit and published by the outbox relay, so handling cannot fail (or lose
/// the event) because Kafka is momentarily unavailable.
/// </summary>
public sealed class TransactionCategorizedEventHandler(
    IFraudEvaluationService evaluationService,
    IValidator<TransactionCategorizedEvent> validator,
    ILogger<TransactionCategorizedEventHandler> logger) : IServiceEventHandler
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
            logger.LogDebug("Transaction {TransactionId} evaluated clean.", transaction.TransactionId);
        }
    }
}
