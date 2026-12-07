namespace NServiceBusPerformanceTest;

public sealed class SmallMessageHandler(ReceiveTracker tracker) : IHandleMessages<SmallMessage>
{
    public Task Handle(SmallMessage message, IMessageHandlerContext context)
    {
        Console.WriteLine($"Received {nameof(SmallMessage)} {message.Id} ({message.Name})");
        tracker.MessageReceived();
        return Task.CompletedTask;
    }
}

public sealed class MediumMessageHandler(ReceiveTracker tracker) : IHandleMessages<MediumMessage>
{
    public Task Handle(MediumMessage message, IMessageHandlerContext context)
    {
        Console.WriteLine($"Received {nameof(MediumMessage)} {message.OrderNumber} with {message.Lines.Count} line(s)");
        tracker.MessageReceived();
        return Task.CompletedTask;
    }
}

public sealed class LargeMessageHandler(ReceiveTracker tracker) : IHandleMessages<LargeMessage>
{
    public Task Handle(LargeMessage message, IMessageHandlerContext context)
    {
        var itemCount = message.Sections.Sum(section => section.Items.Count);
        Console.WriteLine($"Received {nameof(LargeMessage)} {message.CatalogId} with {message.Sections.Count} section(s) and {itemCount} item(s)");
        tracker.MessageReceived();
        return Task.CompletedTask;
    }
}
