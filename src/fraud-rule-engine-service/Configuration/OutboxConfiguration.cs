using fraud_rule_engine_service.Outbox;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace fraud_rule_engine_service.Configuration;

public static class OutboxConfiguration
{
    public static IServiceCollection AddOutboxRelay(this IServiceCollection services, IConfiguration configuration)
    {
        services
            .AddOptions<OutboxOptions>()
            .Bind(configuration.GetSection(OutboxOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IOutboxRelay, OutboxRelay>();
        services.AddHostedService<OutboxRelayWorker>();

        return services;
    }
}
