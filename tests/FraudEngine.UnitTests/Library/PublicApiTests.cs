using FraudEngine.Domain.Rules;
using Shouldly;

namespace FraudEngine.UnitTests.Library;

/// <summary>
/// Everything public is a promise to the people using the package: removing or changing it breaks their
/// build. Adding to this list is allowed, but has to be done on purpose.
/// </summary>
public class PublicApiTests
{
    [Fact]
    public void ThePackage_ExposesOnlyTheseTypes() =>
        typeof(RuleSet).Assembly.GetExportedTypes().Select(type => type.Name).Order(StringComparer.Ordinal).ShouldBe(
        [
            "FraudAssessment",
            "FraudCaseResult",
            "FraudCaseStatus",
            "FraudRuleOptions",
            "FraudSeverity",
            "ICurrencyConverter",
            "IFraudRule",
            "RuleEvaluationResult",
            "RuleSet",
            "Transaction",
            "TransactionChannel",
            "TransactionEvaluationContext"
        ]);

    /// <summary>Installing the package must not pull anything else into another team's project.</summary>
    [Fact]
    public void ThePackage_NeedsNothingButDotNet() =>
        typeof(RuleSet).Assembly.GetReferencedAssemblies().Select(reference => reference.Name!)
            .ShouldAllBe(name => name.StartsWith("System", StringComparison.Ordinal) || name == "netstandard");
}
