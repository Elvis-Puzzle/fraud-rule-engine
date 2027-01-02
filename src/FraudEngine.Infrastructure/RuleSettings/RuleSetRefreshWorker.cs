using FraudEngine.Application.Services;
using Microsoft.Extensions.Options;

namespace FraudEngine.Infrastructure.RuleSettings;

/// <summary>
/// Loads the rule settings before any message is consumed, then keeps them up to date. Without valid
/// settings at startup the worker refuses to start; a later failure keeps the last good settings,
/// because slightly old limits are better than no fraud detection.
/// </summary>
public sealed partial class RuleSetRefreshWorker(
    IServiceScopeFactory scopeFactory,
    ActiveRuleSet activeRuleSet,
    IOptions<RuleSettingsOptions> options,
    TimeProvider timeProvider,
    ILogger<RuleSetRefreshWorker> logger) : BackgroundService
{
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await RefreshAsync(cancellationToken);
        LogLoaded(activeRuleSet.Current.Version);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.RefreshIntervalSeconds), timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var previous = activeRuleSet.Current.Version;
            try
            {
                await RefreshAsync(stoppingToken);
                if (activeRuleSet.Current.Version != previous)
                {
                    LogLoaded(activeRuleSet.Current.Version);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogRefreshFailed(ex, previous);
            }
        }
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        activeRuleSet.Replace(await scope.ServiceProvider.GetRequiredService<RuleSetLoader>().LoadAsync(cancellationToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Using rule settings version {Version}.")]
    private partial void LogLoaded(int version);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not refresh the rule settings. Still using version {Version}.")]
    private partial void LogRefreshFailed(Exception exception, int version);
}
