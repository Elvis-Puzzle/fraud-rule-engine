using FraudEngine.Infrastructure.RuleSettings;

namespace FraudEngine.Infrastructure.Configuration;

public static class RuleSettingsConfiguration
{
    /// <summary>Register before the Kafka consumer: hosted services start in order, and it needs the settings.</summary>
    public static IServiceCollection AddRuleSetRefresh(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RuleSettingsOptions>()
            .Bind(configuration.GetSection(RuleSettingsOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddHostedService<RuleSetRefreshWorker>();
        return services;
    }
}
