using FluentValidation;
using FraudEngine.Application.Services;
using FraudEngine.Application.Validation;
using FraudEngine.Domain.Rules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FraudEngine.Application;

/// <summary>Each host registers only the parts it needs: the API never evaluates, the worker never serves queries.</summary>
public static class ApplicationConfiguration
{
    /// <summary>Evaluating incoming transactions (worker only).</summary>
    public static IServiceCollection AddFraudEvaluation(this IServiceCollection services)
    {
        services.AddValidatorsFromAssemblyContaining<TransactionCategorizedEventValidator>();
        services.AddSingleton<ActiveRuleSet>();
        services.AddScoped<RuleSetLoader>();
        services.AddScoped<IFraudEvaluationService, FraudEvaluationService>();
        return services;
    }

    /// <summary>Searching and managing fraud cases (API only).</summary>
    public static IServiceCollection AddFraudCaseQueries(this IServiceCollection services)
    {
        // Only for listing them at /api/v1/rules: codes and names do not depend on the settings.
        foreach (var rule in RuleSet.Create(version: 0, new FraudRuleOptions()).Rules)
        {
            services.AddSingleton(rule);
        }

        return services.AddScoped<IFraudCaseQueryService, FraudCaseQueryService>();
    }

    /// <summary>Changing rule settings and the blacklist (API), and saving the first version (worker, with "-m").</summary>
    public static IServiceCollection AddRuleManagement(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<RuleSettingsService>();
        services.AddScoped<MerchantBlacklistService>();
        return services;
    }
}
