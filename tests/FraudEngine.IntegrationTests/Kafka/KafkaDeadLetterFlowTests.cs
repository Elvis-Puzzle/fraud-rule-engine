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
using FraudEngine.Infrastructure.Kafka.Resilience;
using FraudEngine.IntegrationTests.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using KafkaConsumerWorker = FraudEngine.Infrastructure.Kafka.KafkaConsumerWorker;

namespace FraudEngine.IntegrationTests.Kafka;

/// <summary>
/// Proves, against a real broker, that a poison message is dead-lettered with replayable metadata,
/// is not retried, and does not block the valid message queued behind it on the same partition.
/// </summary>
[Collection(nameof(KafkaMessagingCollection))]
public sealed class KafkaDeadLetterFlowTests(PostgresFixture postgresFixture, KafkaFixture kafkaFixture) : IAsyncLifetime
{
    private ServiceProvider _provider = null!;
    private string _incomingTopic = null!;
    private string _dlqTopic = null!;
    private string _consumerGroup = null!;

    public Task InitializeAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        _incomingTopic = $"test-dlq-incoming-{suffix}";
        _dlqTopic = $"{_incomingTopic}.dlq";
        _consumerGroup = $"test-dlq-group-{suffix}";

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:ReadWrite"] = postgresFixture.ConnectionString,
                ["ConnectionStrings:ReadOnly"] = postgresFixture.ConnectionString,
                ["Kafka:BootstrapServers"] = kafkaFixture.BootstrapAddress,
                ["Kafka:ConsumerGroupId"] = _consumerGroup,
                ["Kafka:IncomingTopic"] = _incomingTopic,
                ["Kafka:DlqTopic"] = _dlqTopic,
                ["Kafka:FraudCaseRaisedTopic"] = $"test-dlq-raised-{suffix}",
                ["Kafka:Retry:InitialBackoffMilliseconds"] = "10",
                ["Kafka:Retry:MaxBackoffMilliseconds"] = "50"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPersistence(configuration);
        services.AddFraudEvaluation();
        services.AddKafkaMessaging(configuration);

        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<ActiveRuleSet>().Replace(RuleSet.Create(1, new FraudRuleOptions()));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _provider.DisposeAsync();

    [Fact]
    public async Task PoisonMessage_IsDeadLetteredWithMetadata_AndDoesNotBlockTheNextValidMessage()
    {
        const string key = "acc-dlq-test"; // same key => same partition => the valid message is queued BEHIND the poison one
        var transactionId = $"txn-{Guid.NewGuid()}";

        await PublishRawAsync(key, "this is not json"u8.ToArray());
        await PublishRawAsync(key, JsonSerializer.SerializeToUtf8Bytes(new TransactionCategorizedEvent
        {
            TransactionId = transactionId,
            AccountId = key,
            CustomerId = "cust-dlq-test",
            Amount = 95_000m,
            Currency = "ZAR",
            Category = "transfer",
            Channel = TransactionChannel.Eft,
            IsNewPayee = true,
            CounterpartyAccountId = "payee-dlq-test",
            CountryCode = "ZA",
            OccurredAt = DateTimeOffset.UtcNow
        }, JsonSerialiserOptions.Default));

        var worker = _provider.GetServices<IHostedService>().OfType<KafkaConsumerWorker>().Single();
        await worker.StartAsync(CancellationToken.None);

        try
        {
            var dead = ConsumeOneRaw(_dlqTopic, TimeSpan.FromSeconds(30));

            Encoding.UTF8.GetString(dead.Message.Value).ShouldBe("this is not json"); // payload untouched => replayable
            Header(dead, DeadLetterHeaders.OriginalTopic).ShouldBe(_incomingTopic);
            Header(dead, DeadLetterHeaders.FailureKind).ShouldBe("Permanent");
            Header(dead, DeadLetterHeaders.Attempts).ShouldBe("1"); // permanent => never retried
            Header(dead, DeadLetterHeaders.ExceptionType).ShouldContain("JsonException");
            Header(dead, DeadLetterHeaders.ConsumerGroup).ShouldBe(_consumerGroup);
            Header(dead, DomainEventHeaders.EventType).ShouldBe(TransactionCategorizedEvent.EventType); // original header preserved
            Header(dead, DeadLetterHeaders.OriginalOffset).ShouldBe("0");

            var fraudCase = await PollUntilAsync(async () =>
            {
                using var scope = _provider.CreateScope();
                var repository = scope.ServiceProvider.GetRequiredService<IFraudCaseQueryRepository>();
                var matches = await repository.GetByTransactionIdAsync(transactionId, CancellationToken.None);
                return matches.Count > 0 ? matches[0] : null;
            }, TimeSpan.FromSeconds(20));

            fraudCase.ShouldNotBeNull("the valid message behind the poison one must still be processed");
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    private static string Header(ConsumeResult<string, byte[]> result, string name) =>
        Encoding.UTF8.GetString(result.Message.Headers.GetLastBytes(name));

    private async Task PublishRawAsync(string key, byte[] payload)
    {
        using var producer = new ProducerBuilder<string, byte[]>(new ProducerConfig { BootstrapServers = kafkaFixture.BootstrapAddress }).Build();
        await producer.ProduceAsync(_incomingTopic, new Message<string, byte[]>
        {
            Key = key,
            Value = payload,
            Headers = new Headers { { DomainEventHeaders.EventType, Encoding.UTF8.GetBytes(TransactionCategorizedEvent.EventType) } }
        });
        producer.Flush(TimeSpan.FromSeconds(10));
    }

    private ConsumeResult<string, byte[]> ConsumeOneRaw(string topic, TimeSpan timeout)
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
            try
            {
                var result = consumer.Consume(TimeSpan.FromSeconds(1));
                if (result is not null && !result.IsPartitionEOF)
                {
                    return result;
                }
            }
            catch (ConsumeException ex) when (ex.Error.Code == ErrorCode.UnknownTopicOrPart)
            {
                // DLQ topic is auto-created on the first dead letter; keep waiting.
            }
        }

        throw new TimeoutException($"No message appeared on '{topic}' within {timeout}.");
    }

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
}
