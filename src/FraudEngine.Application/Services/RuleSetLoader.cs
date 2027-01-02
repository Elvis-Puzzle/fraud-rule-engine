using FraudEngine.Application.Abstractions;
using FraudEngine.Application.Models;
using FraudEngine.Domain.Rules;

namespace FraudEngine.Application.Services;

/// <summary>Builds the rule set from the stored settings and the blacklist.</summary>
public sealed class RuleSetLoader(IRuleSettingsRepository settings, IMerchantBlacklistRepository blacklist)
{
    public async Task<RuleSet> LoadAsync(CancellationToken cancellationToken)
    {
        var active = await settings.GetActiveAsync(cancellationToken)
            ?? throw new InvalidOperationException("No fraud rule settings found. Run the database migrations first (-m).");
        var entries = await blacklist.GetAllActiveAsync(cancellationToken);

        return RuleSet.Create(active.Version, active.Settings with
        {
            BlacklistedMerchantCategoryCodes = ValuesOf(entries, BlacklistKind.MerchantCategoryCode),
            BlacklistedMerchantNames = ValuesOf(entries, BlacklistKind.MerchantName)
        });
    }

    private static string[] ValuesOf(IReadOnlyList<BlacklistEntry> entries, BlacklistKind kind) =>
        [.. entries.Where(entry => entry.Kind == kind).Select(entry => entry.Value)];
}
