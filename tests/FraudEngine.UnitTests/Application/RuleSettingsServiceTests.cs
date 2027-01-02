using System.Text.Json;
using FraudEngine.Application.Abstractions;
using FraudEngine.Application.Models;
using FraudEngine.Application.Services;
using FraudEngine.Domain.Rules;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Shouldly;

namespace FraudEngine.UnitTests.Application;

public class RuleSettingsServiceTests
{
    private readonly Mock<IRuleSettingsRepository> _repository = new();
    private readonly RuleSettingsService _service;

    public RuleSettingsServiceTests()
    {
        var active = new RuleSettingsVersion(3, new FraudRuleOptions { NewPayeeAmountThreshold = 12_345m }, "r", "someone", DateTimeOffset.UnixEpoch);
        _repository.Setup(r => r.GetActiveAsync(It.IsAny<CancellationToken>())).ReturnsAsync(active);
        _repository.Setup(r => r.TryAddAsync(It.IsAny<RuleSettingsVersion>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _service = new RuleSettingsService(_repository.Object, TimeProvider.System, NullLogger<RuleSettingsService>.Instance);
    }

    private Task<RuleSettingsVersion> ChangeAsync(string changes, int basedOn = 3) => _service.ChangeAsync(
        basedOn, JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(changes)!, "risk review", "thandi", CancellationToken.None);

    private void ShouldNotHaveSaved() =>
        _repository.Verify(r => r.TryAddAsync(It.IsAny<RuleSettingsVersion>(), It.IsAny<CancellationToken>()), Times.Never);

    [Fact]
    public async Task Change_SavesTheNextVersion_AndKeepsEverySettingThatWasNotNamed()
    {
        var saved = await ChangeAsync("""{ "highValueThreshold": 40000 }""");

        saved.Version.ShouldBe(4);
        saved.Settings.HighValueThreshold.ShouldBe(40_000m);
        saved.Settings.NewPayeeAmountThreshold.ShouldBe(12_345m);
        saved.CreatedBy.ShouldBe("thandi");
        saved.Reason.ShouldBe("risk review");
    }

    [Theory]
    [InlineData("""{ "highValueTreshold": 40000 }""", "Unknown setting")] // misspelled
    [InlineData("""{ "blacklistedMerchantNames": ["SHOP"] }""", "Unknown setting")] // has its own table
    [InlineData("""{ "highValueThreshold": "lots" }""", "Wrong type")]
    [InlineData("""{ "highValueThreshold": null }""", "Wrong type")]
    [InlineData("""{ "highValueThreshold": -1 }""", "HighValueThreshold")]
    [InlineData("""{ "currencyRates": null }""", "CurrencyRates")]
    [InlineData("""{ "unusualHourTimeZone": "Africa/Nowhere" }""", "not a known time zone")]
    [InlineData("""{ "historyLookbackMinutes": 5 }""", "longest rule window")]
    [InlineData("{}", "at least one")]
    public async Task Change_InvalidSettings_AreRefusedAndNotSaved(string changes, string expectedMessage)
    {
        var error = await Should.ThrowAsync<ArgumentException>(() => ChangeAsync(changes));

        error.Message.ShouldContain(expectedMessage);
        ShouldNotHaveSaved();
    }

    [Fact]
    public async Task Change_BasedOnAnOldVersion_IsAConflict()
    {
        await Should.ThrowAsync<ConflictException>(() => ChangeAsync("""{ "highValueThreshold": 40000 }""", basedOn: 2));
        ShouldNotHaveSaved();
    }

    [Fact]
    public async Task Restore_SavesTheOldSettingsAsANewVersion()
    {
        var old = new RuleSettingsVersion(1, new FraudRuleOptions { HighValueThreshold = 77_000m }, "r", "someone", DateTimeOffset.UnixEpoch);
        _repository.Setup(r => r.GetAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(old);

        var saved = await _service.RestoreAsync(1, basedOnVersion: 3, "limit was too low", "thandi", CancellationToken.None);

        saved.ShouldNotBeNull();
        saved.Version.ShouldBe(4);
        saved.Settings.HighValueThreshold.ShouldBe(77_000m);
        saved.Reason.ShouldBe("Restored version 1: limit was too low");
    }

    [Theory]
    [InlineData(BlacklistKind.MerchantName, "A")] // would match nearly every merchant
    [InlineData(BlacklistKind.MerchantCategoryCode, "79")]
    [InlineData(BlacklistKind.MerchantCategoryCode, "79AB")]
    public async Task Blacklist_RefusesValuesThatWouldMatchTooMuchOrNothing(BlacklistKind kind, string value)
    {
        var repository = new Mock<IMerchantBlacklistRepository>(MockBehavior.Strict); // any save would throw
        var service = new MerchantBlacklistService(repository.Object, TimeProvider.System, NullLogger<MerchantBlacklistService>.Instance);

        await Should.ThrowAsync<ArgumentException>(() => service.AddAsync(kind, value, "reason", "thandi", CancellationToken.None));
    }
}
