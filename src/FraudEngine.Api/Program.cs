using FraudEngine.Api.Common;
using FraudEngine.Api.Common.Middleware;
using FraudEngine.Api.Configuration;
using FraudEngine.Application;
using FraudEngine.Application.Json;
using FraudEngine.Infrastructure.Configuration;
using FraudEngine.Infrastructure.Hosting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Serilog;

return await ServiceRunner.RunAsync(async () =>
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Configuration.AddSharedRuleSettings();
    builder.Host.AddApplicationLogging();

    // Same JSON conventions (camelCase properties and enum names) as the Kafka payloads, so a case
    // looks identical whether it comes from the API or from an event.
    builder.Services
        .AddControllers()
        .AddJsonOptions(options =>
        {
            options.JsonSerializerOptions.PropertyNamingPolicy = JsonSerialiserOptions.Default.PropertyNamingPolicy;
            options.JsonSerializerOptions.DefaultIgnoreCondition = JsonSerialiserOptions.Default.DefaultIgnoreCondition;
            foreach (var converter in JsonSerialiserOptions.Default.Converters)
            {
                options.JsonSerializerOptions.Converters.Add(converter);
            }
        });

    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddOpenApiDocumentation();

    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
    builder.Services.AddAuthorization();

    builder.Services.AddScoped<IApplicationContext, ApplicationContext>();

    builder.Services.AddFraudRules(builder.Configuration); // for listing them at /api/v1/rules
    builder.Services.AddFraudCaseQueries();
    builder.Services.AddPersistence(builder.Configuration);
    builder.Services.AddApplicationHealthChecks(builder.Configuration);

    builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
    builder.Services.AddProblemDetails();

    var app = builder.Build();

    app.UseSerilogRequestLogging();
    app.UseMiddleware<CorrelationIdMiddleware>();
    app.UseExceptionHandler();

    if (!app.Environment.IsProduction())
    {
        app.UseSwagger();
        app.UseSwaggerUI();
    }

    app.UseAuthentication();
    app.UseAuthorization();

    app.MapControllers();
    app.MapApplicationHealthChecks();

    await app.RunAsync();
});
