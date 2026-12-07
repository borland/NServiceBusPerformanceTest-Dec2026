namespace NServiceBusPerformanceTest;

public sealed class SmallMessageHandler(Benchmark benchmark) : IHandleMessages<SmallMessage>
{
    public Task Handle(SmallMessage message, IMessageHandlerContext context) => benchmark.Handle(context);
}

public sealed class MediumMessageHandler(Benchmark benchmark) : IHandleMessages<MediumMessage>
{
    public Task Handle(MediumMessage message, IMessageHandlerContext context) => benchmark.Handle(context);
}

public sealed class LargeMessageHandler(Benchmark benchmark) : IHandleMessages<LargeMessage>
{
    public Task Handle(LargeMessage message, IMessageHandlerContext context) => benchmark.Handle(context);
}
