using System.Reflection;
using Confluent.Kafka;
using FluentValidation.Results;
using FluentValidation;
using FraudEngine.Infrastructure.Kafka.Options;
using FraudEngine.Infrastructure.Kafka.Resilience;
using FraudEngine.Infrastructure.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace FraudEngine.UnitTests.Kafka;

public class KafkaConsumerWorkerTests
{
    private readonly Mock<IConsumer<string, byte[]>> _consumer = new();
    private readonly Mock<IMessageDispatcher> _messageHandler = new();
    private readonly Mock<IKafkaProducerService> _producer = new();

    private static ConsumeResult<string, byte[]> BuildConsumeResult() => new()
    {
        Topic = "transaction-categorized-events",
        Partition = new Partition(0),
        Offset = new Offset(0),
        Message = new Message<string, byte[]> { Key = "acc-1", Value = "{}"u8.ToArray(), Headers = new Headers() }
    };

    /// <summary>ExecuteAsync loops forever, so the mock hands back one message then throws OperationCanceledException to break the loop.</summary>
    private void SetUpConsumeOnceThenStop(ConsumeResult<string, byte[]> consumeResult)
    {
        var callCount = 0;
        _consumer.Setup(c => c.Consume(It.IsAny<TimeSpan>())).Returns(() =>
        {
            callCount++;
            if (callCount == 1)
            {
                return consumeResult;
            }

            throw new OperationCanceledException();
        });
    }

    /// <summary>Behaves like one partition: Consume moves forward, Seek moves back, and the end stops the loop.</summary>
    private void SetUpPartition(params ConsumeResult<string, byte[]>[] messages)
    {
        var position = 0;
        _consumer.Setup(c => c.Consume(It.IsAny<TimeSpan>()))
            .Returns(() => position < messages.Length ? messages[position++] : throw new OperationCanceledException());
        _consumer.Setup(c => c.Seek(It.IsAny<TopicPartitionOffset>()))
            .Callback<TopicPartitionOffset>(target => position = (int)target.Offset.Value);
    }

    private KafkaConsumerWorker CreateWorker()
    {
        var serviceProvider = new Mock<IServiceProvider>();
        serviceProvider.Setup(sp => sp.GetService(typeof(IMessageDispatcher))).Returns(_messageHandler.Object);

        var scope = new Mock<IServiceScope>();
        scope.Setup(s => s.ServiceProvider).Returns(serviceProvider.Object);

        var scopeFactory = new Mock<IServiceScopeFactory>();
        scopeFactory.Setup(f => f.CreateScope()).Returns(scope.Object);

        return new KafkaConsumerWorker(
            _consumer.Object,
            Options.Create(new KafkaOptions
            {
                // Zero backoff keeps retry tests instant; BackoffPolicyTests covers the delays themselves.
                Retry = new RetryOptions { MaxAttempts = 3, InitialBackoffMilliseconds = 0, MaxBackoffMilliseconds = 0 }
            }),
            scopeFactory.Object,
            _producer.Object,
            TimeProvider.System,
            new LoggerFactory().CreateLogger<KafkaConsumerWorker>());
    }

    private static async Task RunExecuteAsync(KafkaConsumerWorker worker, CancellationToken token = default)
    {
        var method = typeof(KafkaConsumerWorker).GetMethod("ExecuteAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        await (Task)method.Invoke(worker, [token])!;
    }

    private void SetUpDlqPublishCapture(out List<(string Topic, IReadOnlyDictionary<string, string> Headers)> captured)
    {
        var sink = new List<(string, IReadOnlyDictionary<string, string>)>();
        captured = sink;
        _producer
            .Setup(p => p.PublishAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<IReadOnlyDictionary<string, string>?>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, byte[], IReadOnlyDictionary<string, string>?, CancellationToken>((t, _, _, h, _) => sink.Add((t, h!)))
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task ExecuteAsync_MessageHandledSuccessfully_CommitsAndNeverTouchesTheDlq()
    {
        var consumeResult = BuildConsumeResult();
        SetUpConsumeOnceThenStop(consumeResult);
        _messageHandler.Setup(h => h.HandleAsync(consumeResult, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        await RunExecuteAsync(CreateWorker());

        _consumer.Verify(c => c.Commit(consumeResult), Times.Once);
        _producer.Verify(
            p => p.PublishAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<IReadOnlyDictionary<string, string>?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_HandlerThrows_RoutesToDlqAndStillCommits()
    {
        var consumeResult = BuildConsumeResult();
        SetUpConsumeOnceThenStop(consumeResult);
        _messageHandler.Setup(h => h.HandleAsync(consumeResult, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("boom"));
        _producer
            .Setup(p => p.PublishAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<IReadOnlyDictionary<string, string>?>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        await RunExecuteAsync(CreateWorker());

        _producer.Verify(
            p => p.PublishAsync("transaction-categorized-events.dlq", "acc-1", It.IsAny<byte[]>(), It.IsAny<IReadOnlyDictionary<string, string>?>(), It.IsAny<CancellationToken>()),
            Times.Once);
        _consumer.Verify(c => c.Commit(consumeResult), Times.Once);
    }

    /// <summary>A DLQ-publish failure must not crash the host — the task must complete, not throw.</summary>
    [Fact]
    public async Task ExecuteAsync_HandlerThrowsAndDlqPublishAlsoThrows_DoesNotCrashAndDoesNotCommit()
    {
        var consumeResult = BuildConsumeResult();
        SetUpConsumeOnceThenStop(consumeResult);
        _messageHandler.Setup(h => h.HandleAsync(consumeResult, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("boom"));
        _producer
            .Setup(p => p.PublishAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<IReadOnlyDictionary<string, string>?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new KafkaException(new Error(ErrorCode.Local_Transport, "broker unreachable")));

        await RunExecuteAsync(CreateWorker()); // must complete without throwing

        _consumer.Verify(c => c.Commit(It.IsAny<ConsumeResult<string, byte[]>>()), Times.Never);
    }

    /// <summary>
    /// Committing an offset also marks everything before it as done. Moving on after a failed DLQ publish
    /// would therefore lose the message as soon as the next one is committed.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_DlqPublishFails_TriesTheSameMessageAgainBeforeMovingOn()
    {
        var bad = BuildConsumeResult();
        var good = BuildConsumeResult();
        good.Offset = new Offset(1);
        SetUpPartition(bad, good);
        _messageHandler.Setup(h => h.HandleAsync(bad, It.IsAny<CancellationToken>())).ThrowsAsync(new PoisonMessageException("garbled"));
        _messageHandler.Setup(h => h.HandleAsync(good, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _producer
            .SetupSequence(p => p.PublishAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<IReadOnlyDictionary<string, string>?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new KafkaException(new Error(ErrorCode.Local_Transport, "broker unreachable")))
            .Returns(Task.CompletedTask);
        var committed = new List<long>();
        _consumer.Setup(c => c.Commit(It.IsAny<ConsumeResult<string, byte[]>>()))
            .Callback<ConsumeResult<string, byte[]>>(result => committed.Add(result.Offset.Value));

        await RunExecuteAsync(CreateWorker());

        Assert.Equal([0L, 1L], committed);
    }

    [Fact]
    public async Task ExecuteAsync_TransientFailureThenSuccess_RetriesAndNeverDeadLetters()
    {
        var consumeResult = BuildConsumeResult();
        SetUpConsumeOnceThenStop(consumeResult);
        _messageHandler.SetupSequence(h => h.HandleAsync(consumeResult, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db blip"))
            .ThrowsAsync(new InvalidOperationException("db blip"))
            .Returns(Task.CompletedTask);

        await RunExecuteAsync(CreateWorker());

        _messageHandler.Verify(h => h.HandleAsync(consumeResult, It.IsAny<CancellationToken>()), Times.Exactly(3));
        _consumer.Verify(c => c.Commit(consumeResult), Times.Once);
        _producer.Verify(
            p => p.PublishAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<IReadOnlyDictionary<string, string>?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_TransientFailureExhaustsRetries_DeadLettersWithAttemptsAndMetadata()
    {
        var consumeResult = BuildConsumeResult();
        SetUpConsumeOnceThenStop(consumeResult);
        SetUpDlqPublishCapture(out var dlq);
        _messageHandler.Setup(h => h.HandleAsync(consumeResult, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("db down"));

        await RunExecuteAsync(CreateWorker());

        _messageHandler.Verify(h => h.HandleAsync(consumeResult, It.IsAny<CancellationToken>()), Times.Exactly(3));
        var sent = Assert.Single(dlq);
        Assert.Equal("3", sent.Headers[DeadLetterHeaders.Attempts]);
        Assert.Equal("Transient", sent.Headers[DeadLetterHeaders.FailureKind]);
        Assert.Equal("transaction-categorized-events", sent.Headers[DeadLetterHeaders.OriginalTopic]);
        _consumer.Verify(c => c.Commit(consumeResult), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_PermanentFailure_DeadLettersImmediatelyWithoutRetrying()
    {
        var consumeResult = BuildConsumeResult();
        SetUpConsumeOnceThenStop(consumeResult);
        SetUpDlqPublishCapture(out var dlq);
        _messageHandler.Setup(h => h.HandleAsync(consumeResult, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ValidationException([new ValidationFailure("Amount", "must be positive")]));

        await RunExecuteAsync(CreateWorker());

        _messageHandler.Verify(h => h.HandleAsync(consumeResult, It.IsAny<CancellationToken>()), Times.Once);
        var sent = Assert.Single(dlq);
        Assert.Equal("1", sent.Headers[DeadLetterHeaders.Attempts]);
        Assert.Equal("Permanent", sent.Headers[DeadLetterHeaders.FailureKind]);
        _consumer.Verify(c => c.Commit(consumeResult), Times.Once);
    }

    /// <summary>Shutdown is not a poison message: a cancelled handler must not be dead-lettered or committed.</summary>
    [Fact]
    public async Task ExecuteAsync_ShutdownWhileHandling_DoesNotDeadLetterOrCommit()
    {
        var consumeResult = BuildConsumeResult();
        SetUpConsumeOnceThenStop(consumeResult);
        using var cts = new CancellationTokenSource();
        _messageHandler.Setup(h => h.HandleAsync(consumeResult, It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                await cts.CancelAsync();
                throw new OperationCanceledException(cts.Token);
            });

        await RunExecuteAsync(CreateWorker(), cts.Token);

        _producer.Verify(
            p => p.PublishAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<IReadOnlyDictionary<string, string>?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _consumer.Verify(c => c.Commit(It.IsAny<ConsumeResult<string, byte[]>>()), Times.Never);
    }
}
