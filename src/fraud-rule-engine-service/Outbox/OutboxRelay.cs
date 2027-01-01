using fraud_rule_engine_service.Contracts.Events;
using fraud_rule_engine_service.Kafka;
using fraud_rule_engine_service.Kafka.Options;
using fraud_rule_engine_service.Persistence;
using fraud_rule_engine_service.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace fraud_rule_engine_service.Outbox;

/// <summary>
/// Publishes outbox rows to Kafka. Delivery is AT-LEAST-ONCE: if the process dies after the broker
/// accepts a message but before the row is marked processed, the message is published again on the
/// next run — so consumers must be idempotent (the <c>message-id</c> header and the event's own
/// FraudCaseId are the dedup keys).
///
/// Several service instances can run this concurrently: rows are claimed with
/// <c>FOR UPDATE SKIP LOCKED</c>, so each pending row is held by exactly one instance at a time.
/// </summary>
public sealed partial class OutboxRelay(
    ApplicationReadWriteContext context,
    IKafkaProducerService producer,
    IOptions<KafkaOptions> kafkaOptions,
    IOptions<OutboxOptions> outboxOptions,
    TimeProvider timeProvider,
    ILogger<OutboxRelay> logger) : IOutboxRelay
{
    private const int MaxStoredErrorLength = 500;

    public async Task<OutboxRelayResult> RelayPendingAsync(CancellationToken cancellationToken)
    {
        var batchSize = outboxOptions.Value.BatchSize;

        // The claim, the publishes and the "processed" marks share one transaction, so the row locks
        // are held for the whole batch and released together.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var pending = await context.OutboxMessages
            .FromSqlInterpolated($"""
                SELECT * FROM fraud_rule_engine.outbox_messages
                WHERE processed_at IS NULL
                ORDER BY created_at, id
                LIMIT {batchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        var published = 0;
        var failed = false;

        foreach (var message in pending)
        {
            var topic = ResolveTopic(message.EventType);
            if (topic is null)
            {
                // Cannot ever succeed, and must not block the queue behind it. Park it as processed with
                // the reason recorded, and shout.
                message.ProcessedAt = timeProvider.GetUtcNow();
                message.LastError = $"Unroutable event type '{message.EventType}'.";
                LogUnroutable(message.Id, message.EventType);
                continue;
            }

            try
            {
                await producer.PublishAsync(topic, message.MessageKey, message.Payload, BuildHeaders(message), cancellationToken);
                message.ProcessedAt = timeProvider.GetUtcNow();
                message.LastError = null;
                published++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Stop at the first failure so later messages never overtake an earlier one.
                message.Attempts++;
                message.LastError = Truncate(ex.Message);
                failed = true;
                LogPublishFailed(ex, message.Id, message.EventType, message.Attempts);
                break;
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new OutboxRelayResult(published, failed, BatchWasFull: pending.Count == batchSize);
    }

    private string? ResolveTopic(string eventType) =>
        eventType == FraudCaseRaisedEvent.EventType ? kafkaOptions.Value.FraudCaseRaisedTopic : null;

    private static Dictionary<string, string> BuildHeaders(OutboxMessageEntity message)
    {
        var headers = new Dictionary<string, string>
        {
            [DomainEventHeaders.EventType] = message.EventType,
            [DomainEventHeaders.MessageId] = message.Id.ToString()
        };

        if (message.CorrelationId is not null)
        {
            headers[DomainEventHeaders.CorrelationId] = message.CorrelationId;
        }

        return headers;
    }

    private static string Truncate(string value) =>
        value.Length <= MaxStoredErrorLength ? value : value[..MaxStoredErrorLength];

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to publish outbox message {MessageId} ({EventType}); attempt {Attempts}. It stays pending and will be retried.")]
    private partial void LogPublishFailed(Exception exception, Guid messageId, string eventType, int attempts);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Outbox message {MessageId} has unroutable event type '{EventType}' and was parked without being published.")]
    private partial void LogUnroutable(Guid messageId, string eventType);
}
