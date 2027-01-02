using System.Text.Json;
using FraudEngine.Application;
using FraudEngine.Application.Abstractions;
using FraudEngine.Application.Models;
using FraudEngine.Application.Services;
using FraudEngine.Domain.Models;
using FraudEngine.Domain.Rules;
using FraudEngine.Infrastructure.Configuration;
using FraudEngine.Infrastructure.RuleSettings;
using FraudEngine.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;

namespace FraudEngine.IntegrationTests.RuleSettings;

/// <summary>
/// The promise of versioned settings, on a real database: a change applies without a restart, cannot be
/// lost to a simultaneous change, and every case says which version raised it.
/// </summary>
public sealed class RuleSettingsFlowTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly FraudRuleOptions Initial = new()
    {
        BlacklistedMerchantCategoryCodes = ["7995"],
        BlacklistedMerchantNames = ["Shady Shop"]
    };

    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        await using (var context = fixture.CreateReadWriteContext())
        {
            await context.RuleSettingsVersions.ExecuteDeleteAsync();
            await context.MerchantBlacklist.ExecuteDeleteAsync();
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:ReadWrite"] = fixture.ConnectionString,
            ["RuleSettings:RefreshIntervalSeconds"] = "1"
        }).Build();
        _provider = new ServiceCollection()
            .AddLogging()
            .AddPersistence(configuration)
            .AddFraudEvaluation()
            .AddRuleManagement()
            .AddRuleSetRefresh(configuration)
            .BuildServiceProvider();
    }

    public async Task DisposeAsync() => await _provider.DisposeAsync();

    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        using var scope = _provider.CreateScope();
        return await action(scope.ServiceProvider);
    }

    private Task<bool> SeedAsync() => InScopeAsync(async services =>
    {
        await RuleSettingsSeeder.SeedAsync(services, Initial, CancellationToken.None);
        return true;
    });

    private Task<RuleSettingsVersion> ChangeHighValueAsync(int basedOn, int threshold) => InScopeAsync(services =>
        services.GetRequiredService<RuleSettingsService>().ChangeAsync(
            basedOn,
            new Dictionary<string, JsonElement> { ["highValueThreshold"] = JsonSerializer.SerializeToElement(threshold) },
            "risk review", "thandi", CancellationToken.None));

    private Task<FraudCaseResult?> EvaluateAsync(decimal amount, string? merchant = null) => InScopeAsync(services =>
        services.GetRequiredService<IFraudEvaluationService>().EvaluateAsync(new Transaction
        {
            TransactionId = $"txn-{Guid.NewGuid()}",
            AccountId = $"acc-{Guid.NewGuid()}",
            CustomerId = "cust-1",
            Amount = amount,
            Currency = "ZAR",
            Category = "transfer",
            Channel = TransactionChannel.Eft,
            MerchantName = merchant,
            CountryCode = "ZA",
            OccurredAt = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero)
        }, "corr-1", CancellationToken.None));

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(100);
        }

        condition().ShouldBeTrue("the worker did not pick up the change in time");
    }

    [Fact]
    public async Task AChange_AppliesWithoutARestart_AndEachCaseRecordsItsVersion()
    {
        await SeedAsync();
        var active = _provider.GetRequiredService<ActiveRuleSet>();
        var worker = _provider.GetServices<IHostedService>().OfType<RuleSetRefreshWorker>().Single();
        await worker.StartAsync(CancellationToken.None);
        try
        {
            (await EvaluateAsync(45_000m)).ShouldBeNull("45,000 is below the first limit of 50,000");
            (await EvaluateAsync(100m, "The SHADY shop, Durban")).ShouldNotBeNull("the configured blacklist is in use");
            (await EvaluateAsync(100m, "Lucky Dice Online")).ShouldBeNull();

            await ChangeHighValueAsync(basedOn: 1, threshold: 40_000);
            await InScopeAsync(services => services.GetRequiredService<MerchantBlacklistService>()
                .AddAsync(BlacklistKind.MerchantName, "lucky dice", "new report", "thandi", CancellationToken.None));
            await WaitUntilAsync(() => active.Current.Version == 2 && active.Current.Settings.BlacklistedMerchantNames.Length == 2);

            var raised = await EvaluateAsync(45_000m);
            raised.ShouldNotBeNull("45,000 is above the new limit of 40,000");
            (await EvaluateAsync(100m, "Lucky Dice Online")).ShouldNotBeNull();

            var stored = await InScopeAsync(services => services.GetRequiredService<IFraudCaseQueryRepository>()
                .GetByIdAsync(raised.Id, CancellationToken.None));
            stored!.RuleSettingsVersion.ShouldBe(2);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ARefreshThatFails_KeepsTheLastGoodSettings_AndRecovers()
    {
        await SeedAsync();
        var active = _provider.GetRequiredService<ActiveRuleSet>();
        var worker = _provider.GetServices<IHostedService>().OfType<RuleSetRefreshWorker>().Single();
        await worker.StartAsync(CancellationToken.None);
        try
        {
            await using var context = fixture.CreateReadWriteContext();
            await context.Database.ExecuteSqlRawAsync("ALTER TABLE fraud_rule_engine.rule_settings_versions RENAME TO hidden");
            try
            {
                await Task.Delay(2_500); // at least two failed refreshes
                active.Current.Version.ShouldBe(1);
            }
            finally
            {
                await context.Database.ExecuteSqlRawAsync("ALTER TABLE fraud_rule_engine.hidden RENAME TO rule_settings_versions");
            }

            await ChangeHighValueAsync(basedOn: 1, threshold: 40_000);
            await WaitUntilAsync(() => active.Current.Version == 2);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WithoutSettings_TheWorkerRefusesToStart()
    {
        var worker = _provider.GetServices<IHostedService>().OfType<RuleSetRefreshWorker>().Single();

        (await Should.ThrowAsync<InvalidOperationException>(() => worker.StartAsync(CancellationToken.None)))
            .Message.ShouldContain("No fraud rule settings found");
    }

    [Fact]
    public async Task TenPeopleSavingAtOnce_ExactlyOneWins()
    {
        await SeedAsync();

        var attempts = await Task.WhenAll(Enumerable.Range(1, 10).Select(async i =>
        {
            try
            {
                await ChangeHighValueAsync(basedOn: 1, threshold: 40_000 + i);
                return true;
            }
            catch (ConflictException)
            {
                return false;
            }
        }));

        attempts.Count(saved => saved).ShouldBe(1);
        (await InScopeAsync(s => s.GetRequiredService<IRuleSettingsRepository>().ListAsync(10, CancellationToken.None)))
            .Select(v => v.Version).ShouldBe([2, 1]);
    }

    /// <summary>A new deployment runs the same step again. It must not undo changes people have made since.</summary>
    [Fact]
    public async Task SeedingAgain_ChangesNothing_ButCompletesAnInterruptedFirstRun()
    {
        // Interrupted: one blacklist entry was saved, version 1 was not.
        await InScopeAsync(s => s.GetRequiredService<MerchantBlacklistService>()
            .AddAsync(BlacklistKind.MerchantCategoryCode, "7995", "Initial settings", "system", CancellationToken.None));
        await SeedAsync();
        var entries = await InScopeAsync(s => s.GetRequiredService<IMerchantBlacklistRepository>().GetAllActiveAsync(CancellationToken.None));
        entries.Select(e => e.Value).Order().ShouldBe(["7995", "SHADY SHOP"]);

        // Someone takes a merchant off the list, then a new release is deployed.
        var shop = entries.Single(e => e.Value == "SHADY SHOP");
        (await InScopeAsync(s => s.GetRequiredService<MerchantBlacklistService>().RemoveAsync(shop.Id, "thandi", CancellationToken.None))).ShouldBeTrue();
        await SeedAsync();

        (await InScopeAsync(s => s.GetRequiredService<IMerchantBlacklistRepository>().SearchAsync("shady", 10, CancellationToken.None))).ShouldBeEmpty();
        await using var context = fixture.CreateReadWriteContext();
        (await context.MerchantBlacklist.SingleAsync(e => e.Id == shop.Id)).RemovedBy.ShouldBe("thandi");
    }

    [Fact]
    public async Task Blacklist_RefusesDuplicates_ButARemovedMerchantCanBeAddedAgain()
    {
        Task<BlacklistEntry> Add(string name) => InScopeAsync(s => s.GetRequiredService<MerchantBlacklistService>()
            .AddAsync(BlacklistKind.MerchantName, name, "report", "thandi", CancellationToken.None));
        var first = await Add("Fake Store");

        await Should.ThrowAsync<ConflictException>(() => Add(" fake store "));

        await InScopeAsync(s => s.GetRequiredService<MerchantBlacklistService>().RemoveAsync(first.Id, "thandi", CancellationToken.None));
        (await Add("Fake Store")).Id.ShouldNotBe(first.Id);
    }
}
