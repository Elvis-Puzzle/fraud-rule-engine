using System.Text.Json;
using fraud_rule_engine_service.Common.Json;
using fraud_rule_engine_service.Contracts.Events;
using fraud_rule_engine_service.Domain.Models;
using fraud_rule_engine_service.Kafka.Handlers;
using fraud_rule_engine_service.Service;
using fraud_rule_engine_service.Validators;
using FluentValidation;
using Microsoft.Extensions.Logging;
using Moq;
using Shouldly;

namespace fraud_rule_engine_service.UnitTests.Kafka;

public class TransactionCategorizedEventHandlerTests
{
    private readonly Mock<IFraudEvaluationService> _evaluationService = new();

    private TransactionCategorizedEventHandler CreateHandler() => new(
        _evaluationService.Object,
        new TransactionCategorizedEventValidator(),
        new LoggerFactory().CreateLogger<TransactionCategorizedEventHandler>());

    private static byte[] Serialize(TransactionCategorizedEvent @event) =>
        JsonSerializer.SerializeToUtf8Bytes(@event, JsonSerialiserOptions.Default);

    private static TransactionCategorizedEvent ValidEvent(string transactionId = "txn-1") => new()
    {
        TransactionId = transactionId,
        AccountId = "acc-1",
        CustomerId = "cust-1",
        Amount = 500m,
        Currency = "ZAR",
        Category = "groceries",
        Channel = TransactionChannel.Pos,
        CountryCode = "ZA",
        OccurredAt = DateTimeOffset.UtcNow
    };

    [Fact]
    public async Task HandleAsync_InvalidPayload_ThrowsAndNeverEvaluates()
    {
        var invalidEvent = ValidEvent() with { Amount = -1 };
        var handler = CreateHandler();

        await Should.ThrowAsync<ValidationException>(() =>
            handler.HandleAsync(Serialize(invalidEvent), correlationId: null, CancellationToken.None));

        _evaluationService.Verify(
            s => s.EvaluateAsync(It.IsAny<Transaction>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_ValidPayload_EvaluatesTheTransactionWithTheCorrelationId()
    {
        _evaluationService
            .Setup(s => s.EvaluateAsync(It.IsAny<Transaction>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((FraudCaseResult?)null);

        var handler = CreateHandler();
        await handler.HandleAsync(Serialize(ValidEvent("txn-42")), correlationId: "corr-1", CancellationToken.None);

        _evaluationService.Verify(
            s => s.EvaluateAsync(It.Is<Transaction>(t => t.TransactionId == "txn-42"), "corr-1", It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // The outbound event is queued by the evaluation's own commit and published by the outbox relay;
    // the handler has no producer at all, so it cannot fail or lose the event because of the broker.
    [Fact]
    public void Handler_HasNoDependencyOnTheKafkaProducer()
    {
        typeof(TransactionCategorizedEventHandler)
            .GetConstructors()
            .Single()
            .GetParameters()
            .ShouldNotContain(p => p.ParameterType.Name == "IKafkaProducerService");
    }
}
