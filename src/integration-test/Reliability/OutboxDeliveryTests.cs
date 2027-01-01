using System.Collections.Concurrent;
using System.Text.Json;
using fraud_rule_engine_service.Common.Json;
using fraud_rule_engine_service.Contracts.Events;
using fraud_rule_engine_service.Domain.Models;
using fraud_rule_engine_service.Domain.Rules;
using fraud_rule_engine_service.IntegrationTests.Persistence;
using fraud_rule_engine_service.Kafka;
using fraud_rule_engine_service.Kafka.Handlers;
using fraud_rule_engine_service.Kafka.Options;
using fraud_rule_engine_service.Outbox;
using fraud_rule_engine_service.Persistence;
using fraud_rule_engine_service.Persistence.Entities;
using fraud_rule_engine_service.Persistence.Repositories;
using fraud_rule_engine_service.Service;
using fraud_rule_engine_service.Validators;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace fraud_rule_engine_service.IntegrationTests.Reliability;

/// <summary>
/// Guards against the dual-write problem.
///
/// Raising a fraud case touches two systems: Postgres (the case) and Kafka (the
/// fraud-case-raised event). They cannot share one transaction. The handler used to commit the
/// case and THEN publish, so a broker outage at that moment threw out of the handler: the message
/// was dead-lettered even though the case was already stored, and the event was never sent.
///
/// The fix is a transactional outbox: the event is written to the database in the SAME commit as
/// the case, and published later by a relay. These tests run against real Postgres.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class OutboxDeliveryTests(PostgresFixture fixture)
{
    private static OutboxRelay CreateRelay(
        ApplicationReadWriteContext context, IKafkaProducerService producer, int batchSize = 50) => new(
            context,
            producer,
            Options.Create(new KafkaOptions { FraudCaseRaisedTopic = "raised-topic" }),
            Options.Create(new OutboxOptions { BatchSize = batchSize }),
            TimeProvider.System,
            NullLogger<OutboxRelay>.Instance);

    private async Task<Guid> InsertPendingAsync(string eventType = "fraud-case-raised-event", string key = "acc-1", DateTimeOffset? createdAt = null)
    {
        await using var context = fixture.CreateReadWriteContext();
        var id = Guid.NewGuid();
        context.OutboxMessages.Add(new OutboxMessageEntity
        {
            Id = id,
            EventType = eventType,
            MessageKey = key,
            Payload = [1, 2, 3],
            CorrelationId = "corr-x",
            CreatedAt = createdAt ?? DateTimeOffset.UtcNow
        });
        await context.SaveChangesAsync();
        return id;
    }

    private async Task<OutboxMessageEntity> LoadAsync(Guid id)
    {
        await using var context = fixture.CreateReadWriteContext();
        return await context.OutboxMessages.SingleAsync(m => m.Id == id);
    }

    [Fact]
    public async Task WhenKafkaIsDownAtPublishTime_TheMessageIsStillHandled_TheCaseIsStored_AndTheEventIsQueued()
    {
        var transactionId = $"txn-{Guid.NewGuid()}";
        var accountId = $"acc-{Guid.NewGuid()}";
        var payload = JsonSerializer.SerializeToUtf8Bytes(new TransactionCategorizedEvent
        {
            TransactionId = transactionId,
            AccountId = accountId,
            CustomerId = "cust-1",
            Amount = 120_000m, // above the high-value threshold -> a fraud case is raised
            Currency = "ZAR",
            Category = "transfer",
            Channel = TransactionChannel.Eft,
            CountryCode = "ZA",
            OccurredAt = DateTimeOffset.UtcNow
        }, JsonSerialiserOptions.Default);

        await using var context = fixture.CreateReadWriteContext();
        var ruleOptions = Options.Create(new FraudRuleOptions());
        var handler = new TransactionCategorizedEventHandler(
            new FraudEvaluationService(
                [new HighValueTransactionRule(ruleOptions, new ConfiguredCurrencyConverter(ruleOptions))],
                new FraudCaseRepository(context),
                ruleOptions,
                NullLogger<FraudEvaluationService>.Instance),
            new TransactionCategorizedEventValidator(),
            NullLogger<TransactionCategorizedEventHandler>.Instance);

        // No broker is involved in handling at all, so there is nothing for an outage to break.
        await Should.NotThrowAsync(() => handler.HandleAsync(payload, "corr-1", CancellationToken.None));

        await using var readContext = fixture.CreateReadOnlyContext();
        (await new FraudCaseQueryRepository(readContext).GetByTransactionIdAsync(transactionId, CancellationToken.None))
            .Count.ShouldBe(1);

        await using var check = fixture.CreateReadWriteContext();
        var queued = await check.OutboxMessages.SingleAsync(m => m.MessageKey == accountId);
        queued.EventType.ShouldBe(FraudCaseRaisedEvent.EventType);
        queued.ProcessedAt.ShouldBeNull();
        queued.CorrelationId.ShouldBe("corr-1");
        JsonSerializer.Deserialize<FraudCaseRaisedEvent>(queued.Payload, JsonSerialiserOptions.Default)!
            .TransactionId.ShouldBe(transactionId);
    }

    [Fact]
    public async Task Relay_PublishesToTheRoutedTopic_WithMessageIdEventTypeAndCorrelationHeaders_AndMarksItProcessed()
    {
        var id = await InsertPendingAsync(key: $"acc-{Guid.NewGuid()}");
        var producer = new RecordingProducer();

        await using (var context = fixture.CreateReadWriteContext())
        {
            await CreateRelay(context, producer).RelayPendingAsync(CancellationToken.None);
        }

        var published = producer.Published.Single(p => p.Headers![DomainEventHeaders.MessageId] == id.ToString());
        published.Topic.ShouldBe("raised-topic");
        published.Headers![DomainEventHeaders.EventType].ShouldBe("fraud-case-raised-event");
        published.Headers![DomainEventHeaders.CorrelationId].ShouldBe("corr-x");

        (await LoadAsync(id)).ProcessedAt.ShouldNotBeNull();
    }

    /// <summary>
    /// The whole point of the outbox: an outage delays delivery, it never loses the event. The row
    /// stays pending (with the failure recorded), and goes out once the broker is back.
    /// </summary>
    [Fact]
    public async Task WhenTheBrokerIsDown_TheMessageStaysPending_ThenIsDeliveredOnceItRecovers()
    {
        var id = await InsertPendingAsync(key: $"acc-{Guid.NewGuid()}");
        var producer = new RecordingProducer { FailForMessageId = id };

        await using (var context = fixture.CreateReadWriteContext())
        {
            var result = await CreateRelay(context, producer).RelayPendingAsync(CancellationToken.None);
            result.Failed.ShouldBeTrue();
        }

        var afterOutage = await LoadAsync(id);
        afterOutage.ProcessedAt.ShouldBeNull("a failed publish must leave the message pending");
        afterOutage.Attempts.ShouldBe(1);
        afterOutage.LastError.ShouldNotBeNull().ShouldContain("Broker unavailable");

        producer.FailForMessageId = null; // broker recovers

        await using (var context = fixture.CreateReadWriteContext())
        {
            await CreateRelay(context, producer).RelayPendingAsync(CancellationToken.None);
        }

        (await LoadAsync(id)).ProcessedAt.ShouldNotBeNull();
        producer.Published.Count(p => p.Headers![DomainEventHeaders.MessageId] == id.ToString()).ShouldBe(1);
    }

    [Fact]
    public async Task AFailedMessage_StopsTheBatch_SoLaterMessagesNeverOvertakeIt()
    {
        var key = $"acc-{Guid.NewGuid()}";
        var first = await InsertPendingAsync(key: key, createdAt: DateTimeOffset.UtcNow.AddMinutes(-10));
        var second = await InsertPendingAsync(key: key, createdAt: DateTimeOffset.UtcNow.AddMinutes(-9));
        var producer = new RecordingProducer { FailForMessageId = first };

        await using (var context = fixture.CreateReadWriteContext())
        {
            await CreateRelay(context, producer).RelayPendingAsync(CancellationToken.None);
        }

        (await LoadAsync(second)).ProcessedAt.ShouldBeNull("the later message must wait behind the failed earlier one");
        producer.Published.ShouldNotContain(p => p.Headers![DomainEventHeaders.MessageId] == second.ToString());
    }

    /// <summary>
    /// Two service instances relay at the same time. FOR UPDATE SKIP LOCKED means each pending row is
    /// claimed by exactly one of them: nothing is published twice, nothing is skipped.
    /// </summary>
    [Fact]
    public async Task TwoRelaysRunningConcurrently_NeverPublishTheSameMessageTwice()
    {
        var key = $"acc-{Guid.NewGuid()}";
        var ids = new List<Guid>();
        for (var i = 0; i < 40; i++)
        {
            ids.Add(await InsertPendingAsync(key: key, createdAt: DateTimeOffset.UtcNow.AddMinutes(-30 + i * 0.1)));
        }

        var producer = new RecordingProducer { Delay = TimeSpan.FromMilliseconds(5) };

        async Task RunRelayUntilDrainedAsync()
        {
            await using var context = fixture.CreateReadWriteContext();
            OutboxRelayResult result;
            do
            {
                result = await CreateRelay(context, producer, batchSize: 5).RelayPendingAsync(CancellationToken.None);
            }
            while (result.BatchWasFull);
        }

        await Task.WhenAll(RunRelayUntilDrainedAsync(), RunRelayUntilDrainedAsync());

        var mine = producer.Published.Where(p => p.Key == key).ToList();
        mine.Count.ShouldBe(40);
        mine.Select(p => p.Headers![DomainEventHeaders.MessageId]).Distinct().Count()
            .ShouldBe(40, "a message was published more than once");
        foreach (var id in ids)
        {
            (await LoadAsync(id)).ProcessedAt.ShouldNotBeNull();
        }
    }

    [Fact]
    public async Task AnUnroutableEventType_IsParkedWithItsReason_AndDoesNotBlockTheQueue()
    {
        var key = $"acc-{Guid.NewGuid()}";
        var bad = await InsertPendingAsync(eventType: "something-unknown", key: key, createdAt: DateTimeOffset.UtcNow.AddMinutes(-5));
        var good = await InsertPendingAsync(key: key, createdAt: DateTimeOffset.UtcNow.AddMinutes(-4));
        var producer = new RecordingProducer();

        await using (var context = fixture.CreateReadWriteContext())
        {
            var result = await CreateRelay(context, producer).RelayPendingAsync(CancellationToken.None);
            result.Failed.ShouldBeFalse();
        }

        var parked = await LoadAsync(bad);
        parked.ProcessedAt.ShouldNotBeNull();
        parked.LastError.ShouldNotBeNull().ShouldContain("Unroutable");
        (await LoadAsync(good)).ProcessedAt.ShouldNotBeNull();
        producer.Published.ShouldNotContain(p => p.Headers![DomainEventHeaders.MessageId] == bad.ToString());
    }

    /// <summary>Captures published messages; can be told to fail for one message id, or to be slow.</summary>
    private sealed class RecordingProducer : IKafkaProducerService
    {
        public ConcurrentQueue<PublishedMessage> PublishedQueue { get; } = new();
        public IReadOnlyCollection<PublishedMessage> Published => PublishedQueue.ToArray();
        public Guid? FailForMessageId { get; set; }
        public TimeSpan Delay { get; set; }

        public async Task PublishAsync(
            string topic, string key, byte[] value, IReadOnlyDictionary<string, string>? headers, CancellationToken cancellationToken)
        {
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken);
            }

            if (FailForMessageId is { } failId && headers![DomainEventHeaders.MessageId] == failId.ToString())
            {
                throw new InvalidOperationException("Broker unavailable.");
            }

            PublishedQueue.Enqueue(new PublishedMessage(topic, key, headers));
        }
    }

    private sealed record PublishedMessage(string Topic, string Key, IReadOnlyDictionary<string, string>? Headers);
}
