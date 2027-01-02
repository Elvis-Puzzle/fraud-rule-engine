using System.Text.Json;
using System.Text;
using Confluent.Kafka;
using FraudEngine.Application.Abstractions;
using FraudEngine.Application.Contracts;
using FraudEngine.Application.Json;
using FraudEngine.Application;
using FraudEngine.Application.Services;
using FraudEngine.Domain.Models;
using FraudEngine.Domain.Rules;
using FraudEngine.Infrastructure.Configuration;
using FraudEngine.Infrastructure.Kafka;
using FraudEngine.Infrastructure.Outbox;
using FraudEngine.IntegrationTests.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;

namespace FraudEngine.IntegrationTests.Kafka;

/// <summary>
/// End-to-end test of the messaging layer against a real, disposable Kafka broker (see
/// <see cref="KafkaFixture"/>) and a real Postgres database (see
/// <see cref="Persistence.PostgresFixture"/>) — the same production DI wiring
/// (<c>AddPersistence</c>/<c>AddFraudEvaluation</c>/<c>AddKafkaMessaging</c>) used by
/// <c>Program.cs</c>, just pointed at test containers instead of the real infrastructure.
///
/// This complements, rather than replaces, the mocked-consumer unit tests in
/// <c>FraudEngine.UnitTests/Kafka/</c>: those prove the dispatch/commit/DLQ logic in isolation and run in
/// milliseconds; this proves the whole pipeline actually works against the real Kafka wire
/// protocol, including topic subscription, header propagation, and outbound publishing.
/// </summary>
[Collection(nameof(KafkaMessagingCollection))]
public sealed class KafkaMessagingFlowTests(PostgresFixture postgresFixture, KafkaFixture kafkaFixture) : IAsyncLifetime
{
    private ServiceProvider _provider = null!;
    private string _incomingTopic = null!;
    private string _raisedTopic = null!;
    private string _dlqTopic = null!;
    private FlakyDlqProducer _producer = null!;

    public Task InitializeAsync()
    {
        // Unique topic/group names per test run so tests in this class never see each other's
        // messages, without needing to tear down and recreate the shared broker.
        var suffix = Guid.NewGuid().ToString("N")[..8];
        _incomingTopic = $"test-transaction-categorized-events-{suffix}";
        _raisedTopic = $"test-fraud-case-raised-events-{suffix}";
        _dlqTopic = $"{_incomingTopic}.dlq";

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:ReadWrite"] = postgresFixture.ConnectionString,
                ["ConnectionStrings:ReadOnly"] = postgresFixture.ConnectionString,
                ["Kafka:BootstrapServers"] = kafkaFixture.BootstrapAddress,
                ["Kafka:ConsumerGroupId"] = $"test-group-{suffix}",
                ["Kafka:IncomingTopic"] = _incomingTopic,
                ["Kafka:DlqTopic"] = _dlqTopic,
                ["Kafka:FraudCaseRaisedTopic"] = _raisedTopic
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPersistence(configuration);
        services.AddFraudEvaluation();
        services.AddKafkaMessaging(configuration);
        services.AddOutboxRelay(configuration);
        services.AddSingleton<KafkaProducerService>();
        services.AddSingleton<IKafkaProducerService>(provider =>
            _producer = new FlakyDlqProducer(provider.GetRequiredService<KafkaProducerService>(), _dlqTopic));

        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<ActiveRuleSet>().Replace(RuleSet.Create(1, new FraudRuleOptions()));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _provider.DisposeAsync();

    [Fact]
    public async Task TransactionCategorizedEvent_PublishedToARealBroker_IsConsumedEvaluatedPersistedAndRepublished()
    {
        // Arrange: publish straight onto the real topic, exactly as the upstream categorization
        // system would — no test doubles anywhere on the messaging side.
        var transactionId = $"txn-{Guid.NewGuid()}";
        // 95,000 is above both HighValueThreshold (50,000) and NewPayeeAmountThreshold (15,000).
        var @event = BuildEvent(transactionId, amount: 95_000m);

        await PublishAsync(_incomingTopic, transactionId, TransactionCategorizedEvent.EventType, @event);

        // Act: start the real KafkaConsumerWorker — a real Confluent.Kafka consumer talking to the
        // real broker, wired through exactly the same DI registrations Program.cs uses.
        var worker = _provider.GetServices<IHostedService>().OfType<KafkaConsumerWorker>().Single();
        await worker.StartAsync(CancellationToken.None);

        // The fraud-case-raised event is queued in the outbox by the evaluation's commit and published
        // by the relay — start the real relay worker too, exactly as the host would.
        var relayWorker = _provider.GetServices<IHostedService>().OfType<OutboxRelayWorker>().Single();
        await relayWorker.StartAsync(CancellationToken.None);

        try
        {
            // Assert: the fraud case shows up in the real Postgres read model...
            var fraudCase = await PollUntilAsync(
                async () =>
                {
                    using var scope = _provider.CreateScope();
                    var queryRepository = scope.ServiceProvider.GetRequiredService<IFraudCaseQueryRepository>();
                    var matches = await queryRepository.GetByTransactionIdAsync(transactionId, CancellationToken.None);
                    return matches.Count > 0 ? matches[0] : null;
                },
                TimeSpan.FromSeconds(20));

            fraudCase.ShouldNotBeNull();
            fraudCase.Severity.ShouldBe(FraudSeverity.High);
            fraudCase.TriggeredRules.ShouldContain(r => r.RuleCode == "HIGH_VALUE");
            fraudCase.TriggeredRules.ShouldContain(r => r.RuleCode == "NEW_PAYEE_LARGE_TRANSFER");

            // ...and the outbound fraud-case-raised event actually reached the real broker too.
            var raisedEvent = ConsumeOne<FraudCaseRaisedEvent>(
                _raisedTopic, TimeSpan.FromSeconds(15), e => e.TransactionId == transactionId);
            raisedEvent.ShouldNotBeNull();
            raisedEvent.TransactionId.ShouldBe(transactionId);
            raisedEvent.FraudCaseId.ShouldBe(fraudCase.Id);
            raisedEvent.TriggeredRuleCodes.ShouldContain("HIGH_VALUE");
            raisedEvent.TriggeredRuleCodes.ShouldContain("NEW_PAYEE_LARGE_TRANSFER");
        }
        finally
        {
            await relayWorker.StopAsync(CancellationToken.None);
            await worker.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>Losing a message is the one thing this service must not do, so prove the rewind on a real broker.</summary>
    [Fact]
    public async Task DlqPublishFailsOnce_BadMessageStillReachesTheDlqAndTheNextOneIsProcessed()
    {
        var invalidId = $"txn-invalid-{Guid.NewGuid()}";
        var validId = $"txn-valid-{Guid.NewGuid()}";
        await PublishAsync(_incomingTopic, "acc-broker-test", TransactionCategorizedEvent.EventType, BuildEvent(invalidId, amount: -1m));
        await PublishAsync(_incomingTopic, "acc-broker-test", TransactionCategorizedEvent.EventType, BuildEvent(validId, amount: 95_000m));
        var worker = _provider.GetServices<IHostedService>().OfType<KafkaConsumerWorker>().Single(); // also creates _producer
        _producer.FailNextDlqPublish = true;

        await worker.StartAsync(CancellationToken.None);
        try
        {
            ConsumeOne<TransactionCategorizedEvent>(_dlqTopic, TimeSpan.FromSeconds(20)).TransactionId.ShouldBe(invalidId);
            _producer.FailNextDlqPublish.ShouldBeFalse("the first publish should have been attempted and failed");

            var processed = await PollUntilAsync(
                async () =>
                {
                    using var scope = _provider.CreateScope();
                    var queryRepository = scope.ServiceProvider.GetRequiredService<IFraudCaseQueryRepository>();
                    var matches = await queryRepository.GetByTransactionIdAsync(validId, CancellationToken.None);
                    return matches.Count > 0 ? matches[0] : null;
                },
                TimeSpan.FromSeconds(20));
            processed.ShouldNotBeNull();
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    private static TransactionCategorizedEvent BuildEvent(string transactionId, decimal amount) => new()
    {
        TransactionId = transactionId,
        AccountId = "acc-broker-test",
        CustomerId = "cust-broker-test",
        Amount = amount,
        Currency = "ZAR",
        Category = "transfer",
        Channel = TransactionChannel.Eft,
        IsNewPayee = true,
        CounterpartyAccountId = "payee-broker-test",
        CountryCode = "ZA",
        OccurredAt = DateTimeOffset.UtcNow
    };

    private async Task PublishAsync<TEvent>(string topic, string key, string eventType, TEvent @event)
        where TEvent : DomainEvent
    {
        var config = new ProducerConfig { BootstrapServers = kafkaFixture.BootstrapAddress };
        using var producer = new ProducerBuilder<string, byte[]>(config).Build();

        var payload = JsonSerializer.SerializeToUtf8Bytes(@event, JsonSerialiserOptions.Default);
        var message = new Message<string, byte[]>
        {
            Key = key,
            Value = payload,
            Headers = new Headers { { DomainEventHeaders.EventType, Encoding.UTF8.GetBytes(eventType) } }
        };

        await producer.ProduceAsync(topic, message);
        producer.Flush(TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// Returns the first matching message on <paramref name="topic"/>, within <paramref name="timeout"/>. The
    /// database is shared, so the relay may also publish events that other tests left in the outbox.
    /// </summary>
    private TEvent ConsumeOne<TEvent>(string topic, TimeSpan timeout, Func<TEvent, bool>? matches = null)
    {
        var config = new ConsumerConfig
        {
            BootstrapServers = kafkaFixture.BootstrapAddress,
            GroupId = $"test-reader-{Guid.NewGuid():N}",
            AutoOffsetReset = AutoOffsetReset.Earliest
        };
        using var consumer = new ConsumerBuilder<string, byte[]>(config).Build();
        consumer.Subscribe(topic);

        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            ConsumeResult<string, byte[]>? result;
            try
            {
                result = consumer.Consume(TimeSpan.FromSeconds(1));
            }
            catch (ConsumeException ex) when (ex.Error.Code == ErrorCode.UnknownTopicOrPart)
            {
                // Delivery is asynchronous (the outbox relay publishes shortly after the commit), so the
                // topic may not exist yet. Keep waiting until the deadline.
                continue;
            }

            if (result is not null && !result.IsPartitionEOF)
            {
                var message = JsonSerializer.Deserialize<TEvent>(result.Message.Value, JsonSerialiserOptions.Default)
                    ?? throw new InvalidOperationException($"Payload on '{topic}' deserialized to null.");
                if (matches is null || matches(message))
                {
                    return message;
                }
            }
        }

        throw new TimeoutException($"No message appeared on '{topic}' within {timeout}.");
    }

    /// <summary>Polls <paramref name="probe"/> until it returns a non-null result or <paramref name="timeout"/> elapses.</summary>
    private static async Task<T?> PollUntilAsync<T>(Func<Task<T?>> probe, TimeSpan timeout) where T : class
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var result = await probe();
            if (result is not null)
            {
                return result;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }

        return null;
    }

    /// <summary>The real producer, except that one dead-letter publish can be made to fail.</summary>
    private sealed class FlakyDlqProducer(KafkaProducerService inner, string dlqTopic) : IKafkaProducerService
    {
        public bool FailNextDlqPublish { get; set; }

        public Task PublishAsync(
            string topic, string key, byte[] value, IReadOnlyDictionary<string, string>? headers, CancellationToken cancellationToken)
        {
            if (FailNextDlqPublish && topic == dlqTopic)
            {
                FailNextDlqPublish = false;
                throw new KafkaException(new Error(ErrorCode.Local_Transport, "simulated broker failure"));
            }

            return inner.PublishAsync(topic, key, value, headers, cancellationToken);
        }
    }
}
