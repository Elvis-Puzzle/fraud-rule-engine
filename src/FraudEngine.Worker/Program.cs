using FraudEngine.Application;
using FraudEngine.Infrastructure.Configuration;
using FraudEngine.Infrastructure.Hosting;
using FraudEngine.Infrastructure.Persistence;
using FraudEngine.Infrastructure.RuleSettings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

return await ServiceRunner.RunAsync(async () =>
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Host.AddApplicationLogging();

    builder.Services.AddFraudEvaluation();
    builder.Services.AddRuleManagement();
    builder.Services.AddPersistence(builder.Configuration);
    builder.Services.AddRuleSetRefresh(builder.Configuration);
    builder.Services.AddKafkaMessaging(builder.Configuration);
    builder.Services.AddOutboxRelay(builder.Configuration);
    builder.Services.AddApplicationHealthChecks(builder.Configuration);

    var app = builder.Build();

    // "-m" applies pending database migrations, saves the first rule settings and exits, so they ship in the same image as the code
    // that needs them. Only this host owns the schema.
    if (args.Contains("-m"))
    {
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationReadWriteContext>().Database.MigrateAsync();
        var initial = scope.ServiceProvider.GetRequiredService<IOptions<RuleSettingsOptions>>().Value.Initial;
        await RuleSettingsSeeder.SeedAsync(scope.ServiceProvider, initial, CancellationToken.None);
        return;
    }

    app.MapApplicationHealthChecks();

    await app.RunAsync();
});
