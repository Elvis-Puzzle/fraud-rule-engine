namespace FraudEngine.Infrastructure.Persistence.Entities;

/// <summary>One row of the transactional outbox: an event waiting to be (or already) published to Kafka.</summary>
public sealed class OutboxMessageEntity
{
    public Guid Id { get; set; }
    public required string EventType { get; set; }
    public required string MessageKey { get; set; }
    public required byte[] Payload { get; set; }
    public string? CorrelationId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Null until the relay has successfully published the message.</summary>
    public DateTimeOffset? ProcessedAt { get; set; }

    /// <summary>Failed publish attempts so far — for alerting on a stuck message.</summary>
    public int Attempts { get; set; }

    public string? LastError { get; set; }
}
