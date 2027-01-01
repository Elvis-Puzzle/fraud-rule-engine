namespace FraudEngine.Infrastructure.Outbox;

public interface IOutboxRelay
{
    /// <summary>Claims one batch of pending messages and tries to publish them, oldest first.</summary>
    Task<OutboxRelayResult> RelayPendingAsync(CancellationToken cancellationToken);
}

/// <param name="Published">Messages successfully published (and marked processed) in this batch.</param>
/// <param name="Failed">True if a publish failed; the batch stopped there, leaving the rest pending.</param>
/// <param name="BatchWasFull">True if the batch hit its size limit, so more messages are probably waiting.</param>
public sealed record OutboxRelayResult(int Published, bool Failed, bool BatchWasFull);
