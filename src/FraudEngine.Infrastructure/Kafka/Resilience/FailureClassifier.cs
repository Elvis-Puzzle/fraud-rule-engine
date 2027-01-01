using System.Text.Json;
using FluentValidation;

namespace FraudEngine.Infrastructure.Kafka.Resilience;

/// <summary>
/// Decides whether a handler failure is worth retrying. The default is deliberately
/// <see cref="FailureKind.Transient"/>: an unknown failure gets a bounded number of retries and then
/// lands in the DLQ with full metadata. Defaulting to permanent would silently skip messages that
/// only failed because a dependency was briefly down.
/// </summary>
public static class FailureClassifier
{
    public static FailureKind Classify(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is ValidationException or JsonException or PoisonMessageException)
            {
                return FailureKind.Permanent;
            }
        }

        return FailureKind.Transient;
    }
}
