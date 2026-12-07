using System.Diagnostics;

namespace NServiceBusPerformanceTest;

// Seeds `parallelism + backlog` messages; each handled message sends one replacement until the duration has
// elapsed, so the number of messages in the system stays constant and nothing is left behind when the run ends.
// The endpoint processes at most `parallelism` at once, so `backlog` messages are always waiting in the queue,
// which stops the transport from polling an empty queue.
public sealed class Benchmark(MessageKind kind, int parallelism, int backlog, TimeSpan duration)
{
    const string RunIdHeader = "NServiceBusPerformanceTest.RunId";

    readonly string runId = Guid.NewGuid().ToString();
    readonly TaskCompletionSource drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    long deadlineTimestamp = long.MaxValue;
    long processed;
    long staleDropped;
    int finished;

    // Built once and reused, so generating sample data isn't part of what's measured.
    public object Message { get; } = MessageFactory.Create(kind, 0);

    public long Processed => Interlocked.Read(ref processed);

    public long StaleDropped => Interlocked.Read(ref staleDropped);

    // Completes when every in-flight message has been handled after the duration elapsed.
    public Task Drained => drained.Task;

    public async Task Start(IMessageSession session)
    {
        Volatile.Write(ref deadlineTimestamp, Stopwatch.GetTimestamp() + (long)(duration.TotalSeconds * Stopwatch.Frequency));
        for (var i = 0; i < parallelism + backlog; i++)
        {
            await session.Send(Message, CreateSendOptions());
        }
    }

    public async Task Handle(IMessageHandlerContext context)
    {
        if (!context.MessageHeaders.TryGetValue(RunIdHeader, out var messageRunId) || messageRunId != runId)
        {
            // Left in the queue by an earlier run: consume it without sending a replacement.
            Interlocked.Increment(ref staleDropped);
            return;
        }

        if (Stopwatch.GetTimestamp() < Volatile.Read(ref deadlineTimestamp))
        {
            await context.Send(Message, CreateSendOptions());
            Interlocked.Increment(ref processed);
        }
        else if (Interlocked.Increment(ref finished) == parallelism + backlog)
        {
            drained.TrySetResult();
        }
    }

    SendOptions CreateSendOptions()
    {
        var options = new SendOptions();
        options.RouteToThisEndpoint();
        options.SetHeader(RunIdHeader, runId);
        return options;
    }
}
