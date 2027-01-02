using System.Text.Json;
using System.Text.Json.Nodes;
using FraudEngine.Application.Abstractions;
using FraudEngine.Application.Json;
using FraudEngine.Application.Models;
using FraudEngine.Domain.Rules;

namespace FraudEngine.Application.Services;

/// <summary>
/// Changes rule settings by adding versions. Every change names the version it was based on, so two
/// people editing at the same time get a conflict instead of silently overwriting each other.
/// </summary>
public sealed partial class RuleSettingsService(
    IRuleSettingsRepository repository, TimeProvider timeProvider, ILogger<RuleSettingsService> logger)
{
    /// <summary>Saves the first version from configuration. Does nothing when settings already exist.</summary>
    /// <returns>True if the settings were created by this call.</returns>
    public async Task<bool> SeedAsync(FraudRuleOptions initial, CancellationToken cancellationToken)
    {
        if (await repository.GetActiveAsync(cancellationToken) is not null)
        {
            return false;
        }

        RuleSet.Create(1, initial); // refuses invalid settings
        return await repository.TryAddAsync(
            new RuleSettingsVersion(1, initial, "Initial settings", "system", timeProvider.GetUtcNow()), cancellationToken);
    }

    /// <param name="changes">Only the settings to change, by name. Everything else keeps its current value.</param>
    public async Task<RuleSettingsVersion> ChangeAsync(
        int basedOnVersion, IReadOnlyDictionary<string, JsonElement> changes, string reason, string changedBy, CancellationToken cancellationToken)
    {
        if (changes.Count == 0)
        {
            throw new ArgumentException("Name at least one setting to change.");
        }

        var active = await GetActiveOrConflictAsync(basedOnVersion, cancellationToken);
        return await SaveAsync(basedOnVersion, Merge(active.Settings, changes), reason, changedBy, cancellationToken);
    }

    /// <summary>Undo: saves the settings of an older version as a new version. History is never rewritten.</summary>
    /// <returns>Null if the version to restore does not exist.</returns>
    public async Task<RuleSettingsVersion?> RestoreAsync(
        int versionToRestore, int basedOnVersion, string reason, string changedBy, CancellationToken cancellationToken)
    {
        var old = await repository.GetAsync(versionToRestore, cancellationToken);
        if (old is null)
        {
            return null;
        }

        await GetActiveOrConflictAsync(basedOnVersion, cancellationToken);
        return await SaveAsync(basedOnVersion, old.Settings, $"Restored version {versionToRestore}: {reason}", changedBy, cancellationToken);
    }

    private async Task<RuleSettingsVersion> GetActiveOrConflictAsync(int basedOnVersion, CancellationToken cancellationToken)
    {
        var active = await repository.GetActiveAsync(cancellationToken);
        return active?.Version == basedOnVersion ? active : throw Conflict(basedOnVersion);
    }

    private async Task<RuleSettingsVersion> SaveAsync(
        int basedOnVersion, FraudRuleOptions settings, string reason, string changedBy, CancellationToken cancellationToken)
    {
        RuleSet.Create(basedOnVersion + 1, settings); // refuses invalid settings

        var version = new RuleSettingsVersion(basedOnVersion + 1, settings, reason, changedBy, timeProvider.GetUtcNow());
        // The check above can be passed by two people at once. The version number is the primary key,
        // so the database lets only one of them through.
        if (!await repository.TryAddAsync(version, cancellationToken))
        {
            throw Conflict(basedOnVersion);
        }

        LogChanged(version.Version, changedBy, reason);
        return version;
    }

    private static FraudRuleOptions Merge(FraudRuleOptions current, IReadOnlyDictionary<string, JsonElement> changes)
    {
        var merged = JsonSerializer.SerializeToNode(current, JsonSerialiserOptions.Default)!.AsObject();
        foreach (var (name, value) in changes)
        {
            // A misspelled name must fail loudly: ignoring it would report success and change nothing.
            if (!merged.ContainsKey(name))
            {
                throw new ArgumentException($"Unknown setting '{name}'.");
            }

            merged[name] = JsonNode.Parse(value.GetRawText());
        }

        try
        {
            return merged.Deserialize<FraudRuleOptions>(JsonSerialiserOptions.Default)!;
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"Wrong type of value at '{ex.Path}'.", ex);
        }
    }

    private static ConflictException Conflict(int basedOnVersion) =>
        new($"Version {basedOnVersion} is no longer the current one. Read the current settings and try again.");

    [LoggerMessage(Level = LogLevel.Information, Message = "Rule settings version {Version} saved by {ChangedBy}: {Reason}")]
    private partial void LogChanged(int version, string changedBy, string reason);
}
