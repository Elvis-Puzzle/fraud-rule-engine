using System.Text.Json;
using FraudEngine.Application.Abstractions;
using FraudEngine.Application.Json;
using FraudEngine.Application.Models;
using FraudEngine.Domain.Rules;
using FraudEngine.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace FraudEngine.Infrastructure.Persistence.Repositories;

public sealed class RuleSettingsRepository(ApplicationReadWriteContext writeContext, ApplicationReadOnlyContext readContext)
    : IRuleSettingsRepository
{
    public async Task<RuleSettingsVersion?> GetActiveAsync(CancellationToken cancellationToken) =>
        ToModel(await readContext.RuleSettingsVersions.OrderByDescending(v => v.Version).FirstOrDefaultAsync(cancellationToken));

    public async Task<RuleSettingsVersion?> GetAsync(int version, CancellationToken cancellationToken) =>
        ToModel(await readContext.RuleSettingsVersions.FirstOrDefaultAsync(v => v.Version == version, cancellationToken));

    public async Task<IReadOnlyList<RuleSettingsVersion>> ListAsync(int limit, CancellationToken cancellationToken)
    {
        var entities = await readContext.RuleSettingsVersions
            .OrderByDescending(v => v.Version).Take(limit).ToListAsync(cancellationToken);
        return entities.Select(entity => ToModel(entity)!).ToList();
    }

    public Task<bool> TryAddAsync(RuleSettingsVersion version, CancellationToken cancellationToken)
    {
        writeContext.RuleSettingsVersions.Add(new RuleSettingsVersionEntity
        {
            Version = version.Version,
            Settings = JsonSerializer.Serialize(version.Settings, JsonSerialiserOptions.Default),
            Reason = version.Reason,
            CreatedBy = version.CreatedBy,
            CreatedAt = version.CreatedAt
        });
        return writeContext.TrySaveUniqueAsync(cancellationToken);
    }

    private static RuleSettingsVersion? ToModel(RuleSettingsVersionEntity? entity) => entity is null
        ? null
        : new RuleSettingsVersion(
            entity.Version,
            JsonSerializer.Deserialize<FraudRuleOptions>(entity.Settings, JsonSerialiserOptions.Default)!,
            entity.Reason,
            entity.CreatedBy,
            entity.CreatedAt);
}
