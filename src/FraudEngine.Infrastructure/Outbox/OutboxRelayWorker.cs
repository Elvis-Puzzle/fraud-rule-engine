using Microsoft.Extensions.Options;

namespace FraudEngine.Infrastructure.Outbox;

/// <summary>
/// Runs <see cref="IOutboxRelay"/> in a loop. Idle: sleeps a fixed poll interval. After a failed
/// publish: exponential backoff up to a cap, so a broker outage is not hammered. After a full
/// batch: loops again immediately to drain a backlog.
/// </summary>
public sealed partial class OutboxRelayWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<OutboxOptions> options,
    ILogger<OutboxRelayWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var poll = TimeSpan.FromMilliseconds(options.Value.PollIntervalMilliseconds);
        var maxBackoff = TimeSpan.FromMilliseconds(options.Value.MaxBackoffMilliseconds);
        var backoff = poll;

        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan delay;
            try
            {
                using var scope = scopeFactory.CreateScope();
                var relay = scope.ServiceProvider.GetRequiredService<IOutboxRelay>();
                var result = await relay.RelayPendingAsync(stoppingToken);

                if (result.Failed)
                {
                    delay = backoff;
                    backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, maxBackoff.Ticks));
                }
                else
                {
                    backoff = poll;
                    delay = result.BatchWasFull ? TimeSpan.Zero : poll;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Database unavailable etc. Must not escape: an exception out of ExecuteAsync stops the host.
                LogRelayIterationFailed(ex);
                delay = backoff;
                backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, maxBackoff.Ticks));
            }

            if (delay > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(delay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox relay iteration failed; backing off.")]
    private partial void LogRelayIterationFailed(Exception exception);
}
