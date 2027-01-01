using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using fraud_rule_engine_service.Kafka.Resilience;
using Npgsql;

namespace fraud_rule_engine_service.UnitTests.Kafka;

public class FailureClassifierTests
{
    [Fact]
    public void Classify_ValidationFailure_IsPermanent() =>
        Assert.Equal(FailureKind.Permanent, FailureClassifier.Classify(new ValidationException([new ValidationFailure("Amount", "bad")])));

    [Fact]
    public void Classify_MalformedJson_IsPermanent() =>
        Assert.Equal(FailureKind.Permanent, FailureClassifier.Classify(new JsonException("bad json")));

    [Fact]
    public void Classify_PoisonMessage_IsPermanent() =>
        Assert.Equal(FailureKind.Permanent, FailureClassifier.Classify(new PoisonMessageException("null payload")));

    [Fact]
    public void Classify_DatabaseOutage_IsTransient() =>
        Assert.Equal(FailureKind.Transient, FailureClassifier.Classify(new NpgsqlException("connection refused")));

    [Fact]
    public void Classify_UnknownException_DefaultsToTransient() =>
        Assert.Equal(FailureKind.Transient, FailureClassifier.Classify(new InvalidOperationException("who knows")));

    [Fact]
    public void Classify_WrappedPermanentFailure_IsStillPermanent() =>
        Assert.Equal(FailureKind.Permanent, FailureClassifier.Classify(new InvalidOperationException("wrapper", new JsonException("inner"))));
}
