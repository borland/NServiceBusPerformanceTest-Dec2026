# Benchmarks: stage 3

Stage 3 adds the `RabbitWithoutIdempotency` configuration to the configurations from stage 2, and runs all four at parallelism 1, 10, 100 and 1000. The environment is the same as in stage 2 (refer to `benchmarks-stage-2.md`). The method differences are listed below. For how parallelism maps onto each transport, see `how-concurrency-works.md`.

`RabbitWithManualIdempotency` is the configuration that stage 2 called `RabbitWithoutOutbox`. Only the name changed.

## Transport configurations

| `--transport` | Transport | Transaction mode | Exactly-once processing |
|---|---|---|---|
| `SqlAtomic` | SQL Server, 100 ms queue peek delay (as in Octopus Server) | `SendsAtomicWithReceive` | The receive and the sends commit in the same SQL transaction |
| `RabbitOutbox` | RabbitMQ, conventional routing topology, quorum queues | `ReceiveOnly` | NServiceBus outbox, using SQL persistence (MsSqlServer dialect, `dbo` schema) |
| `RabbitWithManualIdempotency` | RabbitMQ, conventional routing topology, quorum queues | `ReceiveOnly` | The app's own idempotency check (an `INSERT` into `dbo.ProcessedMessages`) |
| `RabbitWithoutIdempotency` | RabbitMQ, conventional routing topology, quorum queues | `ReceiveOnly` | None. Each message goes straight to its handler. A redelivered message is handled again. Doesn't use SQL Server. |

`RabbitWithoutIdempotency` is the baseline: what RabbitMQ costs with no exactly-once protection. The difference between it and the other two RabbitMQ configurations is the cost of their protection.

## Sanity check

Small message, parallelism 1, backlog 10, 5 seconds, Release build. One run each, run one after another.

| `--transport` | Processed | msg/s |
|---|---|---|
| `SqlAtomic` | 1,528 | 305.6 |
| `RabbitOutbox` | 659 | 131.8 |
| `RabbitWithManualIdempotency` | 2,054 | 410.8 |
| `RabbitWithoutIdempotency` | 3,997 | 799.4 |

These are 5-second runs with no warm-up, so they show that each configuration works. Don't use them to compare with the 15-second stage 2 numbers. An earlier `RabbitWithoutIdempotency` run gave 609.6 msg/s, so expect a lot of variation between short runs.

## Method

- **Message:** small (~156 B JSON) only.
- **Parallelism:** 1, 10, 100 and 1000 (this also sets `LimitMessageProcessingConcurrencyTo`).
- **Backlog:** 10 in every run, so the SQL transport's peek never comes back empty.
- **Each run:** 30 seconds. Throughput = messages processed before the deadline / 30.
- **Clean tables:** new in stage 3. Before each run that uses SQL Server, the app truncates every table in the benchmark database: the queue tables, the outbox table and `dbo.ProcessedMessages` (`SqlServerDatabase.TruncateAllTables`). Before this, these tables had grown across every run since stage 1. RabbitMQ queues aren't purged; the drain at the end of each run leaves them empty.
- **Order:** one after another, never in parallel. Parallelism ascending; within each level, transports in the order of the table below.
- **Build:** Release, built once before the matrix.
- **Repeats:** each number comes from a single run, with no warm-up period excluded.

Command (only `--transport` and `--parallelism` change between runs):

```sh
export NSB_SQLSERVER_CONNECTION='Server=localhost;Database=NServiceBusPerfTest;User Id=sa;Password=<password>;TrustServerCertificate=true'
dotnet build -c Release src/NServiceBusPerformanceTest
dotnet run -c Release --no-build --project src/NServiceBusPerformanceTest -- \
  --transport SqlAtomic --message small --parallelism 1 --backlog 10 --duration 30
```

## Results

| Transport | Parallelism | Processed | msg/s | × previous level |
|---|---|---|---|---|
| SqlAtomic | 1 | 10,069 | 335.6 | |
| SqlAtomic | 10 | 56,622 | 1,887.4 | 5.6 |
| SqlAtomic | 100 | 77,009 | 2,567.0 | 1.4 |
| SqlAtomic | 1000 | 102,777 | 3,425.9 | 1.3 |
| RabbitOutbox | 1 | 3,526 | 117.5 | |
| RabbitOutbox | 10 | 34,742 | 1,158.1 | 9.9 |
| RabbitOutbox | 100 | 96,409 | 3,213.6 | 2.8 |
| RabbitOutbox | 1000 | 85,779 | 2,859.3 | 0.9 |
| RabbitWithManualIdempotency | 1 | 12,021 | 400.7 | |
| RabbitWithManualIdempotency | 10 | 79,340 | 2,644.7 | 6.6 |
| RabbitWithManualIdempotency | 100 | 304,809 | 10,160.3 | 3.8 |
| RabbitWithManualIdempotency | 1000 | 344,402 | 11,480.1 | 1.1 |
| RabbitWithoutIdempotency | 1 | 20,831 | 694.4 | |
| RabbitWithoutIdempotency | 10 | 189,640 | 6,321.3 | 9.1 |
| RabbitWithoutIdempotency | 100 | 955,764 | 31,858.8 | 5.0 |
| RabbitWithoutIdempotency | 1000 | 1,258,079 | 41,936.0 | 1.3 |

Notes:

- **No errors:** every run exited normally and drained its in-flight messages. The only warnings were the expected ones (trial licence, MD5 host ID, SQL "Max Pool Size not configured").
- **Duplicates:** `RabbitWithManualIdempotency` skipped 0 duplicates in every run.
- **Left-over messages:** no run dropped any.
- **Connection pool:** the default SqlClient pool is 100 connections. At parallelism 1000, SqlAtomic, RabbitOutbox and RabbitWithManualIdempotency had up to 1000 tasks wanting a connection. No run hit a pool timeout, but tasks queued for connections, which limits what parallelism above about 100 can gain for these three.

### Summary (msg/s)

| Transport | p=1 | p=10 | p=100 | p=1000 |
|---|---|---|---|---|
| SqlAtomic | 335.6 | 1,887.4 | 2,567.0 | 3,425.9 |
| RabbitOutbox | 117.5 | 1,158.1 | 3,213.6 | 2,859.3 |
| RabbitWithManualIdempotency | 400.7 | 2,644.7 | 10,160.3 | 11,480.1 |
| RabbitWithoutIdempotency | **694.4** | **6,321.3** | **31,858.8** | **41,936.0** |

As a percentage of `RabbitWithoutIdempotency` at the same parallelism:

| Transport | p=1 | p=10 | p=100 | p=1000 |
|---|---|---|---|---|
| SqlAtomic | 48% | 30% | 8% | 8% |
| RabbitOutbox | 17% | 18% | 10% | 7% |
| RabbitWithManualIdempotency | 58% | 42% | 32% | 27% |

![Throughput by parallelism](benchmarks-stage-3-throughput.svg)

![Throughput by parallelism, log scale](benchmarks-stage-3-throughput-log.svg)

## Findings

1. **RabbitMQ with no idempotency is the ceiling, and it's far above everything else.** It reached 41,936 msg/s at parallelism 1000 and was still scaling (1.3× from 100 to 1000). At parallelism 1 it was 1.7× the manual idempotency check; at parallelism 1000, 3.7×. Each message costs only a receive, a publish with a broker confirm and an ack, and none of it touches SQL Server.
2. **The manual idempotency check costs more as parallelism grows.** One single-row `INSERT` per message took it from 58% of the ceiling at parallelism 1 to 27% at parallelism 1000. It levelled off at about 10,000–11,500 msg/s from parallelism 100, which is likely what SQL Server can sustain for single-row autocommit inserts (plus waiting for pooled connections) on this machine.
3. **SqlAtomic levels off earliest.** It scaled 5.6× from 1 to 10, then only 1.4× and 1.3×. Each message is a SQL transaction that deletes from and inserts into the same queue table, so concurrent messages compete for one table and its index.
4. **The outbox peaks at parallelism 100, then gets slower.** RabbitOutbox scaled best from 1 to 10 (9.9×) and passed SqlAtomic at parallelism 100 (3,213.6 vs 2,567.0). At 1000 it dropped to 2,859.3. It holds a SQL transaction across several round trips per message, so it likely suffers most from the 100-connection pool and from contention on the outbox table. This hasn't been confirmed.
5. **Exactly-once processing is most of the cost at high parallelism.** At parallelism 100 and 1000, every configuration with exactly-once processing ran at 7–32% of the one without. The difference is almost all SQL Server work, not RabbitMQ.

## Compared with stage 2

At parallelism 1 and 10, stage 3 was the same or slower than stage 2 (stage 2 used 15 s runs, did not wipe tables, and called `RabbitWithManualIdempotency` `RabbitWithoutOutbox`):

| Transport | p=1 stage 2 | p=1 stage 3 | p=10 stage 2 | p=10 stage 3 |
|---|---|---|---|---|
| SqlAtomic | 428.6 | 335.6 | 2,087.0 | 1,887.4 |
| RabbitOutbox | 191.3 | 117.5 | 1,141.1 | 1,158.1 |
| RabbitWithManualIdempotency | 457.9 | 400.7 | 2,942.7 | 2,644.7 |

The parallelism 1 drop was already there before the wipe was added (308.3 and 137.8 msg/s for SqlAtomic and RabbitOutbox in the stopped first attempt), so the wipe didn't cause it. The cause isn't known. It may be machine or Docker state on the day. Repeat runs are needed before relying on differences of this size.

## Caveats and next steps

- **Single runs, no warm-up:** repeat each case before relying on differences of about 10–15% or less.
- **Connection pool not tuned:** above parallelism 100, the three SQL-backed configurations are partly measuring the default 100-connection pool. A run with `Max Pool Size` raised to match parallelism would show whether SQL Server itself or the pool is the limit.
- **Octopus's concurrency:** the ExecutionsEndpoint uses 2 × CPU cores (32 here). That's between the 10 and 100 measured here.
- **Small messages only:** medium and large messages weren't run in stage 3.
- **Local Docker:** RabbitMQ and SQL Server ran in Docker on the same machine as the benchmark, so there was no network latency, and at high parallelism all three competed for the same CPUs.
