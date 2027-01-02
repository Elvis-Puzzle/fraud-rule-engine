using System.Net;
using Confluent.Kafka;
using FraudEngine.Api.Controllers;
using FraudEngine.Infrastructure.Kafka;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;

namespace FraudEngine.UnitTests.Architecture;

/// <summary>Starts the real API host in memory. Needs no database or broker, which is part of the point.</summary>
public sealed class ApiHostTests(WebApplicationFactory<FraudCasesController> factory)
    : IClassFixture<WebApplicationFactory<FraudCasesController>>
{
    [Fact]
    public void Api_RunsNoBackgroundWorkersAndHasNoKafkaClient()
    {
        factory.Services.GetServices<IHostedService>()
            .Select(service => service.GetType().FullName!)
            .ShouldNotContain(name => name.StartsWith("FraudEngine.", StringComparison.Ordinal));
        factory.Services.GetService<IConsumer<string, byte[]>>().ShouldBeNull();
        factory.Services.GetService<IKafkaProducerService>().ShouldBeNull();
    }

    [Theory]
    [InlineData("/health/liveness", HttpStatusCode.OK)]
    [InlineData("/api/v1/rules", HttpStatusCode.Unauthorized)]
    [InlineData("/api/v1/fraud-cases", HttpStatusCode.Unauthorized)]
    [InlineData("/api/v1/rule-settings", HttpStatusCode.Unauthorized)]
    [InlineData("/api/v1/merchant-blacklist", HttpStatusCode.Unauthorized)]
    public async Task Api_StartsWithoutDependencies_AndRequiresAToken(string path, HttpStatusCode expected)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        response.StatusCode.ShouldBe(expected);
    }
}
