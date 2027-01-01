namespace FraudEngine.Infrastructure.Kafka.Resilience;

/// <summary>A message that is structurally unusable. Always permanent: retrying cannot help.</summary>
public sealed class PoisonMessageException(string message) : Exception(message);
