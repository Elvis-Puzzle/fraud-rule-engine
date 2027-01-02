using FraudEngine.Application.Models;

namespace FraudEngine.Application.Abstractions;

public interface IRuleSettingsRepository
{
    /// <summary>The highest version, which is the one in use. Null only before the first migration run.</summary>
    Task<RuleSettingsVersion?> GetActiveAsync(CancellationToken cancellationToken);

    Task<RuleSettingsVersion?> GetAsync(int version, CancellationToken cancellationToken);

    /// <summary>Newest first.</summary>
    Task<IReadOnlyList<RuleSettingsVersion>> ListAsync(int limit, CancellationToken cancellationToken);

    /// <summary>Returns false if that version number was already taken, meaning someone else saved first.</summary>
    Task<bool> TryAddAsync(RuleSettingsVersion version, CancellationToken cancellationToken);
}
