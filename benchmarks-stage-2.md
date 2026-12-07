# Benchmarks: stage 2

NServiceBus throughput on three transport configurations, with small, medium and large messages, at parallelism 1:

- SQL Server with `SendsAtomicWithReceive`.
- RabbitMQ with the NServiceBus outbox.
- RabbitMQ without the outbox, plus a hand-rolled idempotency check.

## Environment

| | |
|---|---|
| Machine | Apple M4 Max, 16 logical CPUs, 64 GiB RAM |
| SQL Server | Microsoft SQL Server 2025 in Docker (`mcr.microsoft.com/mssql/server:latest`), on localhost. The same server as stage 1. |
| RabbitMQ | RabbitMQ 4.4.1 in Docker (`rabbitmq:4-management`), on localhost |
| Runtime | .NET 10 (`net10.0`), **Release** build. Built with SDK 11.0.100. |
| Packages | NServiceBus 10.2.10, NServiceBus.Transport.SqlServer 9.3.0, NServiceBus.RabbitMQ 11.2.2, NServiceBus.Persistence.Sql 9.1.0 |
| Code | Commit `f8a1011` |

## Transport configurations

| `--transport` | Transport | Transaction mode | Exactly-once processing |
|---|---|---|---|
| `SqlAtomic` | SQL Server, 100 ms queue peek delay (as in Octopus Server) | `SendsAtomicWithReceive` | The receive and the sends commit in the same SQL transaction |
| `RabbitOutbox` | RabbitMQ, conventional routing topology, quorum queues | `ReceiveOnly` | NServiceBus outbox, using SQL persistence (MsSqlServer dialect, `dbo` schema) |
| `RabbitWithoutOutbox` | RabbitMQ, conventional routing topology, quorum queues | `ReceiveOnly` | The app's own idempotency check (see below). No outbox and no persistence. |

**Idempotency check (`RabbitWithoutOutbox` only):**

- **Where:** a pipeline behavior on the incoming physical message, before deserialization and before the handler (`IdempotencyBehavior.cs`).
- **What it does:** on its own connection (`Enlist=false`, autocommit), it upserts the message ID into `dbo.ProcessedMessages` with `MERGE ... WITH (TABLOCKX, HOLDLOCK)`. If the ID is already there, the message is a duplicate and the handler is skipped.
- **Lock scope:** the exclusive table lock is held only for that one statement, not while the message is processed.
- **Duplicates:** the benchmark sends none, so these runs measure what the check costs.

## Method

- **Messages in flight:** the endpoint sends messages to itself. At start it seeds `parallelism + backlog` messages = 1 + 10. Each handled message sends one replacement, so the number of messages stays constant.
- **Concurrency:** parallelism 1, so 10 messages always wait in the queue.
- **Why backlog 10:** a first pass with backlog 0 was abandoned. SqlAtomic was capped at about 8.6 msg/s by the 100 ms peek delay (see stage 1), so the comparison measured polling, not the transports.
- **Each run:** 15 seconds. Throughput = messages processed before the deadline / 15.
- **Order:** runs went one after another, never in parallel: SqlAtomic, then RabbitOutbox, then RabbitWithoutOutbox, each in the order small, medium, large. All runs used the same SQL database (`NServiceBusPerfTest`) and the same RabbitMQ broker.
- **Repeats:** each number comes from a single run, with no warm-up period excluded.

Command (only `--transport` and `--message` change between runs):

```sh
export NSB_SQLSERVER_CONNECTION='Server=localhost;Database=NServiceBusPerfTest;User Id=sa;Password=<password>;TrustServerCertificate=true'
dotnet build -c Release src/NServiceBusPerformanceTest
dotnet run -c Release --no-build --project src/NServiceBusPerformanceTest -- \
  --transport SqlAtomic --message small --parallelism 1 --backlog 10 --duration 15
```

## Results

| Transport | Message | Size (JSON) | Processed | msg/s |
|---|---|---|---|---|
| SqlAtomic | Small | ~156 B | 6,429 | 428.6 |
| SqlAtomic | Medium | ~4.1 KB | 6,279 | 418.6 |
| SqlAtomic | Large | ~99 KB | 3,179 | 211.9 |
| RabbitOutbox | Small | ~156 B | 2,869 | 191.3 |
| RabbitOutbox | Medium | ~4.1 KB | 2,614 | 174.3 |
| RabbitOutbox | Large | ~99 KB | 1,416 | 94.4 |
| RabbitWithoutOutbox | Small | ~156 B | 7,463 | 497.5 |
| RabbitWithoutOutbox | Medium | ~4.1 KB | 6,895 | 459.7 |
| RabbitWithoutOutbox | Large | ~99 KB | 3,004 | 200.3 |

Notes:

- **No errors:** every run completed, and the in-flight messages drained.
- **Duplicates:** `RabbitWithoutOutbox` skipped 0 duplicates in every run.
- **Left-over message:** `RabbitOutbox` small dropped 1 message left over from the abandoned backlog-0 pass. It wasn't counted.

### Summary (msg/s)

| Transport | Small | Medium | Large |
|---|---|---|---|
| SqlAtomic | 428.6 | 418.6 | 211.9 |
| RabbitOutbox | 191.3 | 174.3 | 94.4 |
| RabbitWithoutOutbox | **497.5** | **459.7** | 200.3 |

## Findings

1. **RabbitMQ without the outbox was the fastest for small and medium messages.**
   - It was 16% above SqlAtomic for small messages and 10% above for medium.
   - For large messages the two were about level: 200.3 vs 211.9 msg/s, which is within single-run variance.
   - The hand-rolled check costs one small SQL round trip per message: a single-row `MERGE`.
2. **The outbox cost more than half the throughput.**
   - RabbitOutbox reached 41–45% of the RabbitWithoutOutbox rate at every message size.
   - In the abandoned backlog-0 pass, RabbitOutbox small was about the same (186.4 msg/s), so its limit isn't the queue. The likely limit is the outbox's SQL work for each message: it checks the outbox record, stores the outgoing messages, then marks them dispatched.
3. **Message size matters on every transport.**
   - Medium (~4 KB) messages cost only 2–9% compared with small ones.
   - Large (~99 KB) messages roughly halve the rate on all three transports.
   - For RabbitOutbox the large message is paid twice, on the broker and in the outbox table.
4. **SqlAtomic is consistent with stage 1.**
   - Small messages, backlog 10 and 100 ms peek delay: 428.6 msg/s in Release, against 433.1 in Debug in stage 1.
   - Large messages: 211.9 vs 172.8 msg/s. That's within what single runs have varied by so far.

## Caveats and next steps

- **Single runs, no warm-up:** each case was run once with nothing excluded. Repeat each case before relying on differences of about 10% or less, such as SqlAtomic vs RabbitWithoutOutbox.
- **Parallelism 1 only:**
  - The `TABLOCKX` in the idempotency check serializes the check across concurrent messages, so RabbitWithoutOutbox may scale differently at higher parallelism.
  - Octopus's ExecutionsEndpoint uses a concurrency of 2 × CPU cores, which would be 32 here.
- **Local Docker:** RabbitMQ and SQL Server both ran in Docker on the same machine as the benchmark. Network latency to a real server would add to every round trip, and would hurt RabbitOutbox (several SQL round trips per message) most.
- **Table growth:** `dbo.ProcessedMessages` and the outbox table grow across runs. The outbox cleanup runs on its default schedule. The idempotency table is never cleaned up.
