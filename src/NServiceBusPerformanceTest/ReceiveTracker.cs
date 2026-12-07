namespace NServiceBusPerformanceTest;

public sealed class ReceiveTracker(int expected)
{
    readonly TaskCompletionSource allReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
    int received;

    public Task AllReceived => allReceived.Task;

    public int Received => Volatile.Read(ref received);

    public void MessageReceived()
    {
        if (Interlocked.Increment(ref received) >= expected)
        {
            allReceived.TrySetResult();
        }
    }
}
