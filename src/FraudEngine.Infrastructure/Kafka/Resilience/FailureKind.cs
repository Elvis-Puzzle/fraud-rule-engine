namespace FraudEngine.Infrastructure.Kafka.Resilience;

public enum FailureKind
{
    /// <summary>Retrying the same bytes can never succeed (malformed or invalid message).</summary>
    Permanent,

    /// <summary>The message may be fine; something around it failed (database, network, timeout).</summary>
    Transient
}
