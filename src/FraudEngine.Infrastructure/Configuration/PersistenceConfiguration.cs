using FraudEngine.Application.Abstractions;
using FraudEngine.Infrastructure.Persistence.Repositories;
using FraudEngine.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FraudEngine.Infrastructure.Configuration;

public static class PersistenceConfiguration
{
    public static IServiceCollection AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        var readWriteConnectionString = configuration.GetConnectionString("ReadWrite");
        if (string.IsNullOrWhiteSpace(readWriteConnectionString))
        {
            throw new InvalidOperationException("Missing 'ConnectionStrings:ReadWrite'.");
        }

        var readOnlyConnectionString = configuration.GetConnectionString("ReadOnly");
        if (string.IsNullOrWhiteSpace(readOnlyConnectionString))
        {
            readOnlyConnectionString = readWriteConnectionString;
        }

        services.AddDbContextPool<ApplicationReadWriteContext>(options => options
            .UseNpgsql(readWriteConnectionString, npgsql => npgsql
                .MigrationsHistoryTable("__ef_migrations_history", "fraud_rule_engine"))
            .UseSnakeCaseNamingConvention());

        services.AddDbContextPool<ApplicationReadOnlyContext>(options => options
            .UseNpgsql(readOnlyConnectionString)
            .UseSnakeCaseNamingConvention()
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));

        services.AddScoped<IFraudCaseRepository, FraudCaseRepository>();
        services.AddScoped<IFraudCaseQueryRepository, FraudCaseQueryRepository>();
        services.AddScoped<IRuleSettingsRepository, RuleSettingsRepository>();
        services.AddScoped<IMerchantBlacklistRepository, MerchantBlacklistRepository>();

        return services;
    }
}
