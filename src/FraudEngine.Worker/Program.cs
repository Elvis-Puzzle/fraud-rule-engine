using FraudEngine.Application;
using FraudEngine.Infrastructure.Configuration;
using FraudEngine.Infrastructure.Hosting;
using FraudEngine.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

return await ServiceRunner.RunAsync(async () =>
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Configuration.AddSharedRuleSettings();
    builder.Host.AddApplicationLogging();

    builder.Services.AddFraudRules(builder.Configuration);
    builder.Services.AddFraudEvaluation();
    builder.Services.AddPersistence(builder.Configuration);
    builder.Services.AddKafkaMessaging(builder.Configuration);
    builder.Services.AddOutboxRelay(builder.Configuration);
    builder.Services.AddApplicationHealthChecks(builder.Configuration);

    var app = builder.Build();

    // "-m" applies pending database migrations and exits, so they ship in the same image as the code
    // that needs them. Only this host owns the schema.
    if (args.Contains("-m"))
    {
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationReadWriteContext>().Database.MigrateAsync();
        return;
    }

    app.MapApplicationHealthChecks();

    await app.RunAsync();
});
