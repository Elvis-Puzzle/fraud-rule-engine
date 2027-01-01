using FraudEngine.Infrastructure.Kafka;
using Moq;
using Shouldly;

namespace FraudEngine.UnitTests.Kafka;

public class MessageHandlerRegistryTests
{
    [Fact]
    public void TryGetHandler_RegisteredEventType_ReturnsHandler()
    {
        var handler = Mock.Of<IMessageHandler>(h => h.EventType == "transaction-categorized-event");
        var registry = new MessageHandlerRegistry([handler]);

        var found = registry.TryGetHandler("transaction-categorized-event", out var resolved);

        found.ShouldBeTrue();
        resolved.ShouldBe(handler);
    }

    [Fact]
    public void TryGetHandler_UnregisteredEventType_ReturnsFalse()
    {
        var registry = new MessageHandlerRegistry([]);

        var found = registry.TryGetHandler("unknown-event", out var resolved);

        found.ShouldBeFalse();
        resolved.ShouldBeNull();
    }

    [Fact]
    public void Constructor_DuplicateEventTypeRegistration_Throws()
    {
        var handlerA = Mock.Of<IMessageHandler>(h => h.EventType == "duplicate-event");
        var handlerB = Mock.Of<IMessageHandler>(h => h.EventType == "duplicate-event");

        Should.Throw<InvalidOperationException>(() => new MessageHandlerRegistry([handlerA, handlerB]));
    }

    [Fact]
    public void TryGetHandler_EventTypeLookupIsCaseInsensitive()
    {
        var handler = Mock.Of<IMessageHandler>(h => h.EventType == "Transaction-Categorized-Event");
        var registry = new MessageHandlerRegistry([handler]);

        var found = registry.TryGetHandler("transaction-categorized-event", out _);

        found.ShouldBeTrue();
    }
}
