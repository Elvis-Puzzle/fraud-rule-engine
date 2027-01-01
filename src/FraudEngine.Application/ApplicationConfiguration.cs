using FluentValidation;
using FraudEngine.Application.Services;
using FraudEngine.Application.Validation;
using FraudEngine.Domain.Rules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace FraudEngine.Application;

/// <summary>Each host registers only the parts it needs: the API never evaluates, the worker never serves queries.</summary>
public static class ApplicationConfiguration
{
    /// <summary>The rules and their validated settings. To add a rule, write the class and register it here.</summary>
    public static IServiceCollection AddFraudRules(this IServiceCollection services, IConfiguration configuration)
    {
        services
            .AddOptions<FraudRuleOptions>()
            .Bind(configuration.GetSection(FraudRuleOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<FraudRuleOptions>, FraudRuleOptionsValidator>();
        services.AddSingleton<ICurrencyConverter, ConfiguredCurrencyConverter>();

        services.AddSingleton<IFraudRule, HighValueTransactionRule>();
        services.AddSingleton<IFraudRule, VelocityRule>();
        services.AddSingleton<IFraudRule, StructuringRule>();
        services.AddSingleton<IFraudRule, ImpossibleTravelRule>();
        services.AddSingleton<IFraudRule, UnusualHourRule>();
        services.AddSingleton<IFraudRule, NewPayeeLargeTransferRule>();
        services.AddSingleton<IFraudRule, BlacklistedMerchantRule>();
        services.AddSingleton<IFraudRule, DuplicateTransactionRule>();
        services.AddSingleton<IFraudRule, UnsupportedCurrencyRule>();

        return services;
    }

    /// <summary>Evaluating incoming transactions (worker only).</summary>
    public static IServiceCollection AddFraudEvaluation(this IServiceCollection services)
    {
        services.AddValidatorsFromAssemblyContaining<TransactionCategorizedEventValidator>();
        services.AddScoped<IFraudEvaluationService, FraudEvaluationService>();
        return services;
    }

    /// <summary>Searching and managing fraud cases (API only).</summary>
    public static IServiceCollection AddFraudCaseQueries(this IServiceCollection services) =>
        services.AddScoped<IFraudCaseQueryService, FraudCaseQueryService>();
}
