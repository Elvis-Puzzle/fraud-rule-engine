using System.Text;
using Confluent.Kafka;
using fraud_rule_engine_service.Kafka.Resilience;

namespace fraud_rule_engine_service.UnitTests.Kafka;

public class DeadLetterHeadersTests
{
    private static ConsumeResult<string, byte[]> Result(Headers? headers = null) => new()
    {
        Topic = "transaction-categorized-events",
        Partition = new Partition(3),
        Offset = new Offset(42),
        Message = new Message<string, byte[]> { Key = "acc-1", Value = [1], Headers = headers ?? [] }
    };

    private static readonly DateTimeOffset Now = new(2026, 11, 26, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Build_CarriesEverythingNeededToReplayAndInvestigate()
    {
        var headers = DeadLetterHeaders.Build(Result(), new InvalidOperationException("boom"), FailureKind.Transient, 5, "fraud-group", Now);

        Assert.Equal("transaction-categorized-events", headers[DeadLetterHeaders.OriginalTopic]);
        Assert.Equal("3", headers[DeadLetterHeaders.OriginalPartition]);
        Assert.Equal("42", headers[DeadLetterHeaders.OriginalOffset]);
        Assert.Equal("5", headers[DeadLetterHeaders.Attempts]);
        Assert.Equal("Transient", headers[DeadLetterHeaders.FailureKind]);
        Assert.Equal("System.InvalidOperationException", headers[DeadLetterHeaders.ExceptionType]);
        Assert.Equal("boom", headers[DeadLetterHeaders.ErrorMessage]);
        Assert.Equal("fraud-group", headers[DeadLetterHeaders.ConsumerGroup]);
        Assert.Equal(Now.ToString("O"), headers[DeadLetterHeaders.FailedAt]);
    }

    [Fact]
    public void Build_PreservesOriginalHeaders_SoReplayKeepsEventTypeAndCorrelationId()
    {
        var original = new Headers { { "event-type", Encoding.UTF8.GetBytes("TransactionCategorized") } };

        var headers = DeadLetterHeaders.Build(Result(original), new InvalidOperationException("x"), FailureKind.Permanent, 1, "g", Now);

        Assert.Equal("TransactionCategorized", headers["event-type"]);
    }

    [Fact]
    public void Build_OriginalHeaderCannotSpoofDlqMetadata()
    {
        var original = new Headers { { DeadLetterHeaders.Attempts, Encoding.UTF8.GetBytes("999") } };

        var headers = DeadLetterHeaders.Build(Result(original), new InvalidOperationException("x"), FailureKind.Permanent, 1, "g", Now);

        Assert.Equal("1", headers[DeadLetterHeaders.Attempts]);
    }

    [Fact]
    public void Build_TruncatesHugeErrorMessages_SoTheDlqRecordStaysSmall()
    {
        var headers = DeadLetterHeaders.Build(Result(), new InvalidOperationException(new string('x', 10_000)), FailureKind.Transient, 5, "g", Now);

        Assert.True(headers[DeadLetterHeaders.ErrorMessage].Length <= DeadLetterHeaders.MaxErrorMessageLength);
    }
}
