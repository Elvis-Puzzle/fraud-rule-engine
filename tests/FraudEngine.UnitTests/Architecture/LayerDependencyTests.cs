using System.Reflection;
using FraudEngine.Application.Services;
using FraudEngine.Domain.Rules;
using Shouldly;

namespace FraudEngine.UnitTests.Architecture;

/// <summary>
/// Keeps the layers honest: the rules and use cases must stay usable without a database, a broker
/// or a web server. Breaking a boundary fails the build here instead of relying on code review.
/// </summary>
public sealed class LayerDependencyTests
{
    private static readonly string[] InfrastructureLibraries =
        ["Microsoft.EntityFrameworkCore", "Npgsql", "Confluent", "Microsoft.AspNetCore", "Serilog"];

    [Fact]
    public void Domain_DependsOnNoOtherLayerAndNoInfrastructure() =>
        ForbiddenReferences(typeof(IFraudRule).Assembly, ["FraudEngine.", .. InfrastructureLibraries]).ShouldBeEmpty();

    [Fact]
    public void Application_DependsOnlyOnDomain() =>
        ForbiddenReferences(
            typeof(FraudEvaluationService).Assembly,
            ["FraudEngine.Infrastructure", "FraudEngine.Api", "FraudEngine.Worker", .. InfrastructureLibraries]).ShouldBeEmpty();

    private static List<string> ForbiddenReferences(Assembly assembly, string[] forbiddenPrefixes) =>
        assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => forbiddenPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            .ToList();
}
