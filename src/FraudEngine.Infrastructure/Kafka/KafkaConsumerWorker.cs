using Confluent.Kafka;
using FraudEngine.Infrastructure.Kafka.Options;
using FraudEngine.Infrastructure.Kafka.Resilience;
using Microsoft.Extensions.Options;

namespace FraudEngine.Infrastructure.Kafka;

/// <summary>
/// Background consumer for the incoming transaction-categorized topic.
/// <list type="bullet">
/// <item>Permanent failures (invalid or malformed messages) go straight to the DLQ.</item>
/// <item>Transient failures are retried in place with exponential backoff, then dead-lettered.</item>
/// <item>The offset commits only once the message is handled or safely in the DLQ.</item>
/// <item>Shutdown mid-handling is neither a failure nor a commit: the message is redelivered.</item>
/// </list>
/// Retrying in place blocks the partition (head-of-line blocking). That is deliberate: the
/// messages are ordered per account and the retry budget is small and validated against
/// max.poll.interval.ms. Separate retry
/// topics would unblock the partition, but give up that ordering.
/// </summary>
public sealed partial class KafkaConsumerWorker(
    IConsumer<string, byte[]> consumer,
    IOptions<KafkaOptions> options,
    IServiceScopeFactory scopeFactory,
    IKafkaProducerService producer,
    TimeProvider timeProvider,
    ILogger<KafkaConsumerWorker> logger) : BackgroundService
{
    private readonly KafkaOptions _options = options.Value;
    private readonly BackoffPolicy _backoff = new(options.Value.Retry);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        consumer.Subscribe(_options.IncomingTopic);
        LogSubscribed(_options.IncomingTopic, _options.ConsumerGroupId);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var consumeResult = consumer.Consume(TimeSpan.FromSeconds(1));
                if (consumeResult is null || consumeResult.IsPartitionEOF)
                {
                    continue;
                }

                var safeToCommit = await ProcessAsync(consumeResult, stoppingToken);
                if (safeToCommit)
                {
                    consumer.Commit(consumeResult);
                }
                else
                {
                    // Go back to this message. Reading on would lose it: committing the next offset
                    // also marks every earlier message in the partition as done.
                    consumer.Seek(consumeResult.TopicPartitionOffset);
                    await Task.Delay(_backoff.Delay(_options.Retry.MaxAttempts), timeProvider, stoppingToken);
                }
            }
            catch (ConsumeException ex)
            {
                LogConsumeError(ex, _options.IncomingTopic);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        consumer.Close();
    }

    /// <summary>Returns true if the offset is safe to commit — either the message was handled, or it was safely routed to the DLQ.</summary>
    private async Task<bool> ProcessAsync(ConsumeResult<string, byte[]> consumeResult, CancellationToken cancellationToken)
    {
        var maxAttempts = _options.Retry.MaxAttempts;

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // A fresh scope per attempt: a DbContext that has thrown must not be reused.
                using var scope = scopeFactory.CreateScope();
                var messageHandler = scope.ServiceProvider.GetRequiredService<IMessageDispatcher>();
                await messageHandler.HandleAsync(consumeResult, cancellationToken);
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Shutdown, not a poison message. Propagate: no DLQ, no commit, Kafka redelivers.
                throw;
            }
            catch (Exception ex)
            {
                var kind = FailureClassifier.Classify(ex);

                if (kind == FailureKind.Transient && attempt < maxAttempts)
                {
                    var delay = _backoff.Delay(attempt);
                    LogRetrying(
                        ex, consumeResult.Topic, consumeResult.Partition.Value, consumeResult.Offset.Value, attempt, maxAttempts, delay);
                    await Task.Delay(delay, timeProvider, cancellationToken);
                    continue;
                }

                LogRoutingToDlq(
                    ex, kind, consumeResult.Topic, consumeResult.Partition.Value, consumeResult.Offset.Value, attempt);

                return await TrySendToDlqAsync(consumeResult, ex, kind, attempt, cancellationToken);
            }
        }
    }

    private async Task<bool> TrySendToDlqAsync(
        ConsumeResult<string, byte[]> consumeResult, Exception exception, FailureKind kind, int attempts, CancellationToken cancellationToken)
    {
        try
        {
            var headers = DeadLetterHeaders.Build(
                consumeResult, exception, kind, attempts, _options.ConsumerGroupId, timeProvider.GetUtcNow());

            await producer.PublishAsync(
                _options.DlqTopic, consumeResult.Message.Key, consumeResult.Message.Value, headers, cancellationToken);
            return true;
        }
        catch (Exception dlqException) when (dlqException is not OperationCanceledException)
        {
            // Must not rethrow: an exception escaping a BackgroundService's ExecuteAsync kills the
            // whole host. Returning false makes the caller read this message again.
            LogDlqPublishFailed(
                dlqException, _options.DlqTopic, consumeResult.Topic, consumeResult.Partition.Value, consumeResult.Offset.Value);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Subscribed to {Topic} as consumer group {GroupId}.")]
    private partial void LogSubscribed(string topic, string groupId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Kafka consume error on {Topic}.")]
    private partial void LogConsumeError(Exception exception, string topic);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Transient failure on {Topic} partition {Partition} offset {Offset} (attempt {Attempt}/{MaxAttempts}); retrying in {Delay}.")]
    private partial void LogRetrying(
        Exception exception, string topic, int partition, long offset, int attempt, int maxAttempts, TimeSpan delay);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed ({Kind}) on {Topic} partition {Partition} offset {Offset} after {Attempts} attempt(s); routing to DLQ.")]
    private partial void LogRoutingToDlq(
        Exception exception, FailureKind kind, string topic, int partition, long offset, int attempts);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Failed to publish to DLQ topic {DlqTopic} for message on {Topic} partition {Partition} offset {Offset}; it stays uncommitted and will be tried again.")]
    private partial void LogDlqPublishFailed(
        Exception exception, string dlqTopic, string topic, int partition, long offset);
}
