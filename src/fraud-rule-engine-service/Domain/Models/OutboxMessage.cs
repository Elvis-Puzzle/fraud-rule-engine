namespace fraud_rule_engine_service.Domain.Models;

/// <summary>
/// An event that must be delivered to the message broker, captured as data so it can be stored in
/// the same database transaction as the state change that caused it (the transactional outbox).
/// It deliberately knows nothing about topics: routing is the relay's concern.
/// </summary>
/// <param name="EventType">The domain event type, e.g. <c>fraud-case-raised-event</c>. Used to route to a topic.</param>
/// <param name="Key">The partitioning key (the account id), so events for one account stay ordered.</param>
/// <param name="Payload">The serialised event body.</param>
/// <param name="CorrelationId">Carried through to the message headers for end-to-end tracing.</param>
public sealed record OutboxMessage(string EventType, string Key, byte[] Payload, string? CorrelationId);
