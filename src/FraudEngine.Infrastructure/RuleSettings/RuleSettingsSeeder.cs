using FraudEngine.Application.Abstractions;
using FraudEngine.Application.Models;
using FraudEngine.Application.Services;
using FraudEngine.Domain.Rules;

namespace FraudEngine.Infrastructure.RuleSettings;

public static class RuleSettingsSeeder
{
    /// <summary>
    /// Saves the configured blacklist and then the settings as version 1. Version 1 is the "finished"
    /// marker: if this stops halfway, the next run completes it; once it exists, nothing is touched.
    /// </summary>
    public static async Task SeedAsync(IServiceProvider services, FraudRuleOptions initial, CancellationToken cancellationToken)
    {
        if (await services.GetRequiredService<IRuleSettingsRepository>().GetActiveAsync(cancellationToken) is not null)
        {
            return;
        }

        RuleSet.Create(1, initial); // refuse invalid settings before saving anything

        var blacklist = services.GetRequiredService<MerchantBlacklistService>();
        var entries = initial.BlacklistedMerchantCategoryCodes.Select(code => (BlacklistKind.MerchantCategoryCode, code))
            .Concat(initial.BlacklistedMerchantNames.Select(name => (BlacklistKind.MerchantName, name)));
        foreach (var (kind, value) in entries)
        {
            try
            {
                await blacklist.AddAsync(kind, value, "Initial settings", "system", cancellationToken);
            }
            catch (ConflictException)
            {
                // Already added by an earlier, interrupted run.
            }
        }

        await services.GetRequiredService<RuleSettingsService>().SeedAsync(initial, cancellationToken);
    }
}
