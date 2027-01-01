using System.Text;
using Confluent.Kafka;

namespace FraudEngine.Infrastructure.Kafka.Resilience;

/// <summary>
/// Builds the headers for a dead-lettered message. The payload and the original headers are kept
/// byte-for-byte so the message can be replayed to the source topic unchanged; the <c>dlq-*</c>
/// headers say where it came from and why it failed.
/// </summary>
public static class DeadLetterHeaders
{
    public const string OriginalTopic = "dlq-original-topic";
    public const string OriginalPartition = "dlq-original-partition";
    public const string OriginalOffset = "dlq-original-offset";
    public const string Attempts = "dlq-attempts";
    public const string FailureKind = "dlq-failure-kind";
    public const string ExceptionType = "dlq-exception-type";
    public const string ErrorMessage = "dlq-error-message";
    public const string ConsumerGroup = "dlq-consumer-group";
    public const string FailedAt = "dlq-failed-at";

    public const int MaxErrorMessageLength = 1_024;

    public static Dictionary<string, string> Build(
        ConsumeResult<string, byte[]> consumeResult,
        Exception exception,
        Resilience.FailureKind kind,
        int attempts,
        string consumerGroup,
        DateTimeOffset failedAt)
    {
        var headers = new Dictionary<string, string>();

        // Original headers first, so the dlq-* metadata written after always wins a name clash.
        foreach (var header in consumeResult.Message.Headers ?? [])
        {
            headers[header.Key] = Encoding.UTF8.GetString(header.GetValueBytes());
        }

        var message = exception.Message.Length > MaxErrorMessageLength
            ? exception.Message[..MaxErrorMessageLength]
            : exception.Message;

        headers[OriginalTopic] = consumeResult.Topic;
        headers[OriginalPartition] = consumeResult.Partition.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        headers[OriginalOffset] = consumeResult.Offset.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        headers[Attempts] = attempts.ToString(System.Globalization.CultureInfo.InvariantCulture);
        headers[FailureKind] = kind.ToString();
        headers[ExceptionType] = exception.GetType().FullName ?? exception.GetType().Name;
        headers[ErrorMessage] = message;
        headers[ConsumerGroup] = consumerGroup;
        headers[FailedAt] = failedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        return headers;
    }
}
