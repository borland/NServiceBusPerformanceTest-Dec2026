# Benchmarks: stage 2

NServiceBus throughput on three transport configurations, with small, medium and large messages, at parallelism 1 and at parallelism 10:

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
| Code | SqlAtomic and RabbitOutbox: commit `f8a1011` (parallelism 1) and `d750f6e` (parallelism 10); the application code is the same in both. RabbitWithoutOutbox: `d750f6e` plus the `INSERT`-based idempotency check described below. |

## Transport configurations

| `--transport` | Transport | Transaction mode | Exactly-once processing |
|---|---|---|---|
| `SqlAtomic` | SQL Server, 100 ms queue peek delay (as in Octopus Server) | `SendsAtomicWithReceive` | The receive and the sends commit in the same SQL transaction |
| `RabbitOutbox` | RabbitMQ, conventional routing topology, quorum queues | `ReceiveOnly` | NServiceBus outbox, using SQL persistence (MsSqlServer dialect, `dbo` schema) |
| `RabbitWithoutOutbox` | RabbitMQ, conventional routing topology, quorum queues | `ReceiveOnly` | The app's own idempotency check (see below). No outbox and no persistence. |

**Idempotency check (`RabbitWithoutOutbox` only):**

- **Where:** a pipeline behavior on the incoming physical message, before deserialization and before the handler (`IdempotencyBehavior.cs`).
- **What it does:** on its own connection (`Enlist=false`, autocommit), it inserts the message ID into `dbo.ProcessedMessages`. If the insert fails with a duplicate-key error (2627 or 2601), the message is a duplicate and the handler is skipped.
- **Why it's safe:** the primary key on `MessageId` makes SQL Server accept only one insert for each ID, even when inserts race.
- **Lock scope:** only the key lock on the new row, held for that one statement. Messages with different IDs don't block each other.
- **History:** the first version used `MERGE ... WITH (TABLOCKX, HOLDLOCK)`. The table lock serialized every check and capped parallelism 10 at about 720 msg/s. It was replaced, and the RabbitWithoutOutbox runs were done again. See `idempotency-strategies.md`.
- **Duplicates:** the benchmark sends none, so these runs measure what the check costs.

## Method

- **Messages in flight:** the endpoint sends messages to itself. At start it seeds `parallelism + backlog` messages: 1 + 10 at parallelism 1, and 10 + 10 at parallelism 10. Each handled message sends one replacement, so the number of messages stays constant.
- **Concurrency:** parallelism 1 or 10 (this also sets `LimitMessageProcessingConcurrencyTo`). In both cases, 10 messages always wait in the queue.
- **Why backlog 10:** a first pass with backlog 0 was abandoned. SqlAtomic was capped at about 8.6 msg/s by the 100 ms peek delay (see stage 1), so the comparison measured polling, not the transports.
- **Each run:** 15 seconds. Throughput = messages processed before the deadline / 15.
- **Order:** runs went one after another, never in parallel, in three batches:
  1. SqlAtomic and RabbitOutbox at parallelism 1.
  2. SqlAtomic and RabbitOutbox at parallelism 10, in a later session.
  3. RabbitWithoutOutbox at parallelism 1, then at parallelism 10, after the idempotency check was replaced.

  Within each batch, transports ran in the order listed and message sizes in the order small, medium, large. All runs used the same SQL database (`NServiceBusPerfTest`) and the same RabbitMQ broker.
- **Repeats:** each number comes from a single run, with no warm-up period excluded.

Command (only `--transport`, `--message` and `--parallelism` change between runs):

```sh
export NSB_SQLSERVER_CONNECTION='Server=localhost;Database=NServiceBusPerfTest;User Id=sa;Password=<password>;TrustServerCertificate=true'
dotnet build -c Release src/NServiceBusPerformanceTest
dotnet run -c Release --no-build --project src/NServiceBusPerformanceTest -- \
  --transport SqlAtomic --message small --parallelism 1 --backlog 10 --duration 15
```

## Results: parallelism 1

| Transport | Message | Size (JSON) | Processed | msg/s |
|---|---|---|---|---|
| SqlAtomic | Small | ~156 B | 6,429 | 428.6 |
| SqlAtomic | Medium | ~4.1 KB | 6,279 | 418.6 |
| SqlAtomic | Large | ~99 KB | 3,179 | 211.9 |
| RabbitOutbox | Small | ~156 B | 2,869 | 191.3 |
| RabbitOutbox | Medium | ~4.1 KB | 2,614 | 174.3 |
| RabbitOutbox | Large | ~99 KB | 1,416 | 94.4 |
| RabbitWithoutOutbox | Small | ~156 B | 6,869 | 457.9 |
| RabbitWithoutOutbox | Medium | ~4.1 KB | 7,094 | 472.9 |
| RabbitWithoutOutbox | Large | ~99 KB | 2,551 | 170.1 |

Notes:

- **No errors:** every run completed, and the in-flight messages drained.
- **Duplicates:** `RabbitWithoutOutbox` skipped 0 duplicates in every run.
- **Left-over message:** `RabbitOutbox` small dropped 1 message left over from the abandoned backlog-0 pass. It wasn't counted.

### Summary (msg/s)

| Transport | Small | Medium | Large |
|---|---|---|---|
| SqlAtomic | 428.6 | 418.6 | **211.9** |
| RabbitOutbox | 191.3 | 174.3 | 94.4 |
| RabbitWithoutOutbox | **457.9** | **472.9** | 170.1 |

## Results: parallelism 10

Same method, with `--parallelism 10` (10 messages in process, 10 more waiting in the queue).

| Transport | Message | Size (JSON) | Processed | msg/s | × parallelism 1 |
|---|---|---|---|---|---|
| SqlAtomic | Small | ~156 B | 31,305 | 2,087.0 | 4.9 |
| SqlAtomic | Medium | ~4.1 KB | 28,633 | 1,908.9 | 4.6 |
| SqlAtomic | Large | ~99 KB | 17,731 | 1,182.1 | 5.6 |
| RabbitOutbox | Small | ~156 B | 17,117 | 1,141.1 | 6.0 |
| RabbitOutbox | Medium | ~4.1 KB | 16,771 | 1,118.1 | 6.4 |
| RabbitOutbox | Large | ~99 KB | 9,552 | 636.8 | 6.7 |
| RabbitWithoutOutbox | Small | ~156 B | 44,141 | 2,942.7 | 6.4 |
| RabbitWithoutOutbox | Medium | ~4.1 KB | 36,494 | 2,432.9 | 5.1 |
| RabbitWithoutOutbox | Large | ~99 KB | 27,319 | 1,821.3 | 10.7 |

Notes:

- **No errors:** every run completed, and the in-flight messages drained.
- **Duplicates:** `RabbitWithoutOutbox` skipped 0 duplicates in every run.
- **Left-over messages:** no run dropped any.

### Summary (msg/s)

| Transport | Small | Medium | Large |
|---|---|---|---|
| SqlAtomic | 2,087.0 | 1,908.9 | 1,182.1 |
| RabbitOutbox | 1,141.1 | 1,118.1 | 636.8 |
| RabbitWithoutOutbox | **2,942.7** | **2,432.9** | **1,821.3** |

## Findings: parallelism 1

1. **RabbitMQ without the outbox was the fastest for small and medium messages.**
   - It was 7% above SqlAtomic for small messages and 13% above for medium. Both differences are close to single-run variance.
   - For large messages SqlAtomic was faster: 211.9 vs 170.1 msg/s.
   - The idempotency check costs one small SQL round trip per message: a single-row `INSERT`.
2. **The outbox cost more than half the throughput.**
   - RabbitOutbox reached 37–56% of the RabbitWithoutOutbox rate.
   - In the abandoned backlog-0 pass, RabbitOutbox small was about the same (186.4 msg/s), so its limit isn't the queue. The likely limit is the outbox's SQL work for each message: it checks the outbox record, stores the outgoing messages, then marks them dispatched.
3. **Message size matters on every transport.**
   - Medium (~4 KB) messages cost little compared with small ones: 2–9% on SqlAtomic and RabbitOutbox. RabbitWithoutOutbox medium was 3% faster than small, which is variance.
   - Large (~99 KB) messages cost 51–63% on all three transports.
   - For RabbitOutbox the large message is paid twice, on the broker and in the outbox table.
4. **SqlAtomic is consistent with stage 1.**
   - Small messages, backlog 10 and 100 ms peek delay: 428.6 msg/s in Release, against 433.1 in Debug in stage 1.
   - Large messages: 211.9 vs 172.8 msg/s. That's within what single runs have varied by so far.

## Findings: parallelism 10

1. **RabbitMQ without the outbox was the fastest at every message size.**
   - It was 41% above SqlAtomic for small messages, 27% above for medium and 54% above for large.
   - It scaled 5.1–6.4× from parallelism 1 for small and medium messages. Large messages scaled 10.7×. Part of that is probably a low parallelism 1 result: the earlier large run at parallelism 1, with the old check, gave 200.3 msg/s.
2. **SqlAtomic scaled 4.6–5.6×.** It sends and receives in one SQL transaction, so all of its work competes for the same database.
3. **The outbox scaled well, 6.0–6.7×, but stayed well behind.**
   - RabbitOutbox reached 35–46% of the RabbitWithoutOutbox rate, and 54–59% of the SqlAtomic rate.
   - Its SQL work for each message uses row locks, so concurrent messages don't block each other. But it does several SQL round trips per message, against one for the idempotency check.
4. **Message size matters more at parallelism 10 for RabbitWithoutOutbox.**
   - Medium messages cost 17% compared with small ones on RabbitWithoutOutbox, and 2–9% on the other two transports.
   - Large messages cost 38% on RabbitWithoutOutbox, and about 44% on SqlAtomic and RabbitOutbox.

## Caveats and next steps

- **Single runs, no warm-up:** each case was run once with nothing excluded. Repeat each case before relying on differences of about 10–15% or less, such as SqlAtomic vs RabbitWithoutOutbox at parallelism 1.
- **Different sessions:** RabbitWithoutOutbox ran in a later session than the other two transports. The machine and the Docker containers were the same.
- **Parallelism 1 and 10 only:**
  - Octopus's ExecutionsEndpoint uses a concurrency of 2 × CPU cores, which would be 32 here. That level hasn't been measured.
- **Local Docker:** RabbitMQ and SQL Server both ran in Docker on the same machine as the benchmark. Network latency to a real server would add to every round trip, and would hurt RabbitOutbox (several SQL round trips per message) most.
- **Idempotency check doesn't cover handler failures:** the ID is recorded before the handler runs, and not in the same transaction as the sends. If the handler fails after the ID is recorded, the retry is skipped as a duplicate. The benchmark measures only what the check costs.
- **Table growth:** `dbo.ProcessedMessages` and the outbox table grow across runs. The outbox cleanup runs on its default schedule. The idempotency table is never cleaned up.
