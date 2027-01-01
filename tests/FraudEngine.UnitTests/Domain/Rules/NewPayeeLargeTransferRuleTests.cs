using FraudEngine.Domain.Models;
using FraudEngine.Domain.Rules;
using FraudEngine.UnitTests.TestHelpers;
using Microsoft.Extensions.Options;
using Shouldly;

namespace FraudEngine.UnitTests.Domain.Rules;

public class NewPayeeLargeTransferRuleTests
{
    private static NewPayeeLargeTransferRule CreateRule() =>
        new(Options.Create(new FraudRuleOptions { NewPayeeAmountThreshold = 15_000m }), TestCurrencyConverter.ZarOnly);

    [Fact]
    public void Evaluate_NewPayeeAboveThreshold_Triggers()
    {
        var rule = CreateRule();

        var result = rule.Evaluate(new TransactionEvaluationContext
        {
            Current = TransactionFactory.Default(amount: 20_000m, isNewPayee: true, counterpartyAccountId: "payee-1"),
            RecentHistory = []
        });

        result.Triggered.ShouldBeTrue();
    }

    [Fact]
    public void Evaluate_ExistingPayeeAboveThreshold_DoesNotTrigger()
    {
        var rule = CreateRule();

        var result = rule.Evaluate(new TransactionEvaluationContext
        {
            Current = TransactionFactory.Default(amount: 20_000m, isNewPayee: false, counterpartyAccountId: "payee-1"),
            RecentHistory = []
        });

        result.Triggered.ShouldBeFalse();
    }

    [Fact]
    public void Evaluate_NewPayeeBelowThreshold_DoesNotTrigger()
    {
        var rule = CreateRule();

        var result = rule.Evaluate(new TransactionEvaluationContext
        {
            Current = TransactionFactory.Default(amount: 500m, isNewPayee: true, counterpartyAccountId: "payee-1"),
            RecentHistory = []
        });

        result.Triggered.ShouldBeFalse();
    }
}
