# Benchmarks: stage 1

The effect of the SQL Server transport's queue peek delay and of a queue backlog on NServiceBus throughput, at parallelism 1.

## Environment

| | |
|---|---|
| Machine | Apple M4 Max, 16 logical CPUs, 64 GiB RAM |
| SQL Server | Microsoft SQL Server 2025 (RTM-CU11) 17.0.5065.9, Enterprise Developer Edition, Linux (Ubuntu 24.04.5 LTS), on localhost |
| Runtime | .NET 10 (`net10.0`), Debug build via `dotnet run` |
| Packages | NServiceBus 10.2.10, NServiceBus.Transport.SqlServer 9.3.0 (the versions Octopus Server uses) |
| Transport | SQL Server, `SendsAtomicWithReceive` |

## Method

- **Messages in flight:** the endpoint sends messages to itself. At start it seeds `parallelism + backlog` messages. Each handled message sends one replacement, so the number of messages stays constant.
- **Concurrency:** limited to `parallelism`, which is 1 for every run. The `backlog` messages are always waiting in the queue.
- **Each run:** 20 seconds. Throughput = messages processed before the deadline / 20.
- **Order:** runs went one after another against the same database. No messages were left over from earlier runs.
- **Repeats:** each number comes from a single run, with no warm-up period excluded.

Command (only `--message` and `--backlog` change between runs):

```sh
dotnet run --project src/NServiceBusPerformanceTest -- --message small --parallelism 1 --backlog 0 --duration 20
```

## Results

### Peek delay 1 s (NServiceBus default)

| Message | Size (JSON) | Backlog | Processed | msg/s |
|---|---|---|---|---|
| Small | ~156 B | 0 | 19 | 0.9 |
| Small | ~156 B | 10 | 8,049 | 402.4 |
| Large | ~99 KB | 0 | 19 | 0.9 |
| Large | ~99 KB | 10 | 4,197 | 209.8 |

### Peek delay 100 ms (Octopus Server's setting)

| Message | Size (JSON) | Backlog | Processed | msg/s |
|---|---|---|---|---|
| Small | ~156 B | 0 | 172 | 8.6 |
| Small | ~156 B | 10 | 8,663 | 433.1 |
| Large | ~99 KB | 0 | 158 | 7.9 |
| Large | ~99 KB | 10 | 3,457 | 172.8 |

### Comparison (msg/s)

| Message | Backlog | 1 s delay | 100 ms delay |
|---|---|---|---|
| Small | 0 | 0.9 | 8.6 |
| Small | 10 | 402.4 | 433.1 |
| Large | 0 | 0.9 | 7.9 |
| Large | 10 | 209.8 | 172.8 |

## Findings

1. **With no backlog, the peek delay sets the throughput.**
   - With 1 message in flight, the transport peeks the queue while the message is still being handled. The replacement isn't committed yet, because `SendsAtomicWithReceive` commits it when the handler completes, so the peek finds nothing and waits the full delay.
   - Each message therefore costs about one peek delay: about 0.9 msg/s at 1 s and about 8 msg/s at 100 ms, for small and large messages alike.
   - Lowering the delay to 100 ms gave a roughly 9x increase.
2. **A backlog removes the peek delay.**
   - With 10 committed messages waiting, every peek finds work. Throughput rises to about 400 msg/s for small messages and about 170–210 msg/s for large ones.
   - In theory the peek delay doesn't affect these runs. The 1 s and 100 ms results differ by 8% for small messages and 18% for large, which is likely run-to-run variance; there was only one run each.
3. **Message size only shows when the transport isn't waiting.** With a backlog, a ~99 KB message is processed at about half the rate of a ~156 B message. Without a backlog, the peek delay hides the difference completely.
4. **What this means for Octopus Server.**
   - Octopus sets a 100 ms peek delay on all SQL endpoints: PR #33934, `ConfigureQueuePeeker` in `Octopus.Core/Infrastructure/ServiceBus/EndpointConfigurationExtensionMethods.cs`.
   - A chain of messages processed one at a time, such as a sequential deployment, is still limited to about 10 messages per second per chain by polling alone, before any handler work.

## Caveats and next steps

- These are single runs of a Debug build, with no warm-up. Repeat each case and use a Release build before relying on small differences, such as the backlog-10 rows.
- Only parallelism 1 was measured. Octopus's ExecutionsEndpoint uses a concurrency of 2 × CPU cores, which would be 32 here.
- Peek delays below 100 ms were not tested. Octopus does not allow them.
