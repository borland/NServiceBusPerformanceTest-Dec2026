# Agents: start here

Read this before working on the project. It records the context, decisions and working conventions from earlier sessions.

## What this project is

This is a .NET 10 console app that benchmarks NServiceBus with the SQL Server transport. It sends one message size (small, medium or large) at a set parallelism for a set duration. At the end it prints the number of messages processed and the messages per second.

The aim is to understand NServiceBus/SQL Server transport throughput as Octopus Server configures it. The Octopus Server source is at `~/Dev/OctopusDeploy/source`.

## Layout

```
NServiceBusPerformanceTest.slnx
README.md                    User-facing docs, written in ASD-STE100 Simplified Technical English (keep that style)
agents-start-here.md         This file
src/NServiceBusPerformanceTest/
  Program.cs                 Parses options, builds a generic host with AddNServiceBusEndpoint, runs the benchmark, prints results
  Options.cs                 Hand-rolled command line parsing and usage text (no System.CommandLine)
  Benchmark.cs               The benchmark loop (see "How the benchmark works")
  Handlers.cs                One thin handler per message type; each calls Benchmark.Handle
  TransportConfiguration.cs  Builds the SqlServer or Learning transport; sets the transaction mode and peek delay
  SqlServerDatabase.cs       Creates the database named in the connection string if it doesn't exist
  Messages/                  SmallMessage (~156 B JSON), MediumMessage (~4 KB), LargeMessage (~99 KB), and a
                             MessageFactory that builds them deterministically from a seed
```

## Versions

- .NET SDK 11 is installed, but the project targets `net10.0` because the user wants .NET 10.
- NServiceBus 10.2.10.
- NServiceBus.Transport.SqlServer 9.3.0. Octopus Server uses the same NServiceBus and SQL transport versions.
- Microsoft.Extensions.Hosting is pinned to 10.0.x to match net10.0. Don't let it float to 11.x.
- Self-hosting through `Endpoint.Start` and `RegisterComponents` is obsolete in NServiceBus 10.2 and becomes an error in 11. Use the generic host with `services.AddNServiceBusEndpoint(...)`, and get `IMessageSession` from DI.

## Running it

A transient local dev SQL Server is available: `localhost`, user `sa`. The user gives the password in the session; don't write it to any file. The `your-password-here` below is a placeholder. The user said it's fine to create databases on it.

```sh
export NSB_SQLSERVER_CONNECTION='Server=localhost;Database=NServiceBusPerfTest;User Id=sa;Password=your-password-here;TrustServerCertificate=true'
dotnet run --project src/NServiceBusPerformanceTest -- --message small --parallelism 1 --backlog 0 --duration 20
```

| Option | Default | Notes |
|---|---|---|
| `-t, --transport SqlAtomic\|RabbitOutbox\|RabbitWithManualIdempotency\|RabbitWithoutIdempotency\|learning` | SqlAtomic | Case-insensitive. The learning transport is file-based in `.learningtransport/` (gitignored) and needs no server |
| `-c, --connection-string` | `$NSB_SQLSERVER_CONNECTION` | Required for SqlAtomic, RabbitOutbox and RabbitWithManualIdempotency (outbox / idempotency table live in SQL Server) |
| `-r, --rabbitmq-connection-string` | `$NSB_RABBITMQ_CONNECTION`, else `host=localhost;username=guest;password=guest` | RabbitOutbox, RabbitWithManualIdempotency and RabbitWithoutIdempotency |
| `-m, --message small\|medium\|large` | small | |
| `-d, --duration <seconds>` | 30 | |
| `-p, --parallelism <n>` | 1 | Also sets `LimitMessageProcessingConcurrencyTo` |
| `-b, --backlog <n>` | 0 | Extra messages kept waiting in the queue |

RabbitMQ runs in Docker (the user has no local RabbitMQ): `docker run -d --name rabbitmq -p 5672:5672 -p 15672:15672 rabbitmq:4-management`, or `docker start rabbitmq` if the container exists.

`sqlcmd` is not installed. The app creates the database itself, and `EnableInstallers()` creates the queue tables.

Expected log noise that you can ignore:

- the trial-license notice
- the MD5 host-ID warning
- the SQL transport "Max Pool Size not configured" warning

## How the benchmark works

- The endpoint sends messages to itself. At start it seeds `parallelism + backlog` messages. Each handled message sends one replacement until the deadline, so the number of messages in the system stays constant and the queue is left empty at the end.
- After the deadline, handlers stop sending replacements. The app waits up to 30 s for all seeded messages to be handled (the "drain").
- Rate = messages processed before the deadline / duration.
- Each run tags its messages with a `NServiceBusPerformanceTest.RunId` header. Messages left over from earlier runs are consumed without a replacement and reported as "Dropped".
- The message instance is built once and reused, so generating sample data isn't measured.
- The transaction mode is explicit per transport, in `TransportConfiguration.cs`:
  - `SqlAtomic`: `SendsAtomicWithReceive`, as the user decided; it matches the Octopus ExecutionsEndpoint. The SQL transport defaults to TransactionScope, which isn't supported on macOS.
  - `RabbitOutbox`: NServiceBus.RabbitMQ 11.2.2, conventional topology, quorum queues, `ReceiveOnly` (the most RabbitMQ supports), plus `EnableOutbox()` with NServiceBus.Persistence.Sql 9.1.0 (MsSqlServer dialect; the same package/version Octopus uses). The installers run `Outbox_Create.sql` against the SQL database. No outbox schema is set, so the table is in `dbo`.
  - `RabbitWithManualIdempotency`: same RabbitMQ setup, no outbox or persistence. Idempotency is hand-rolled, as the user specified, in `IdempotencyBehavior.cs`: a pipeline behavior on `IIncomingPhysicalMessageContext`, registered only for this mode. It inserts the message ID into `dbo.ProcessedMessages` (one connection per message, `Enlist=false`, autocommit) and skips the handler if the insert fails with a duplicate-key error. It was originally a `MERGE ... WITH (TABLOCKX, HOLDLOCK)`, which the user had asked for as "tablock"; that serialized every check, so the user asked for a safer, faster alternative (see `idempotency-strategies.md`). Program creates the table at startup. Rows are never deleted. The benchmark sends no real duplicates; it measures the check's cost. The ID is recorded before the handler runs and isn't in a transaction with the sends, so a handler failure after recording would make the retry look like a duplicate; that's acceptable here because the user only wants the cost of the check.

## Key finding: the SQL transport's queue peek delay

- With parallelism 1 and backlog 0, the rate was about 0.9 msg/s regardless of message size.
- The cause is the SQL transport's queue peeker. While the single message is being handled, it peeks the queue, finds 0 committed messages, and waits `QueuePeeker.Delay` (default 1 s).
- There are two mitigations:
  1. **`--backlog`:** keeps committed messages in the queue, so peeks never come back empty.
  2. **A shorter peek delay:** Octopus Server sets `QueuePeeker.Delay = 100 ms` on all SQL endpoints. The benchmark now does the same, in `TransportConfiguration.cs`.

Results with the **1 s default peek delay** (20 s runs, parallelism 1). For the full before/after comparison with 100 ms, see `benchmarks-stage1.md`:

| Message | Backlog | Processed | msg/s |
|---|---|---|---|
| small | 0 | 19 | 0.9 |
| small | 10 | 8,049 | 402.4 |
| large | 0 | 19 | 0.9 |
| large | 10 | 4,197 | 209.8 |

How Octopus Server configures NServiceBus (verified in `~/Dev/OctopusDeploy/source`):

- **Shared SQL transport setup:** `Octopus.Core/Infrastructure/ServiceBus/EndpointConfigurationExtensionMethods.cs`. `ConfigureSqlTransport` is at lines ~69-109 and `ConfigureQueuePeeker` at lines ~520-581.
- **Queue peeker:**
  - The peek delay defaults to 100 ms; the env var `OCTOPUS__NServiceBus__{endpoint}__QueuePeekerDelayMS` can set it, but not below 100.
  - `MaxRecordsToPeek` keeps the NServiceBus default.
  - It was introduced in PR #33934 (commit `edc3cfdc8a7c`), which says 100 ms is about 20% faster end to end for N=1.
- **ExecutionsEndpoint** (`Octopus.Server/ExecutionsV2/Infrastructure/ExecutionEndpoints/ExecutionsConfiguredEndpoint.cs`): `SendsAtomicWithReceive`, and concurrency of 2 × `Environment.ProcessorCount`.
- **Other settings:** Octopus sets `DefaultSchema = "NSB"`. The benchmark doesn't, because it only changes where the tables live. Octopus sets no circuit breaker, `HeadSweepInterval` or prefetch.
- **In-memory queue:** LowDbUsageExecutionsEndpoint sends messages to itself through a custom in-memory queue (`Octopus.Core/Infrastructure/ServiceBus/LocalInMemoryQueue/`). It isn't used here because it would change what's measured.

## Working conventions (from the user)

- **Delegate routine work to the `haiku-runner` subagent:** builds, test runs, benchmark runs, MCP calls, broad searches and mechanical edits. Give it exact commands and exact code or find/replace text. Have it report short facts, with failures quoted in full. Decisions, design and fixing failures stay with the main agent.
- **Run one subagent at a time per task.** A subagent's hand-back message can arrive after its completion notification. Don't check files early, decide it did nothing and launch a duplicate; that happened once and the user had to point it out.
- **Run benchmarks sequentially, never in parallel,** so runs don't compete for the database.
- **Work directly on `main`.** Don't create branches; this is a test app.
- **Commit only when the user asks.** End each commit message with a `Co-Authored-By` trailer for the model in use. The repo's git identity uses a personal gmail address; the user hasn't asked to change it.
- **README style:** ASD-STE100. Short sentences, active voice, imperative instructions, one instruction per step.

## State when this file was written

- **Committed:**
  - `920ecd4` Initial Commit
  - `1376d6b` send/receive of small/medium/large messages
  - `7330c56` README
  - then a commit adding the benchmark, `--backlog`, the 100 ms peek delay, the updated README, `benchmarks-stage1.md` and this file
- **Stage 1 results:** in `benchmarks-stage1.md`, covering peek delays of 1 s and 100 ms, backlog 0 and 10, small and large messages, parallelism 1.
- **RabbitOutbox, first result** (small, parallelism 1, backlog 0, 5 s, Debug build): 875 processed, 175.0 msg/s.
- **RabbitWithManualIdempotency, first result** (small, parallelism 1, backlog 0, 5 s, Debug build): 2,004 processed, 400.8 msg/s, 0 duplicates skipped.
- **Stage 2 results:** in `benchmarks-stage-2.md`: SqlAtomic vs RabbitOutbox vs RabbitWithManualIdempotency, small/medium/large, parallelism 1, backlog 10, 15 s, Release build. The user scrapped a backlog-0 pass because the SQL peek delay dominated it; use a backlog when comparing transports. Small msg/s: SqlAtomic 428.6, RabbitOutbox 191.3, RabbitWithManualIdempotency 457.9. Run matrices from a background script with Monitor so the user sees each result as it lands.
- **Stage 2, parallelism 10:** also in `benchmarks-stage-2.md`, same matrix with `--parallelism 10`. Small msg/s: SqlAtomic 2,087.0, RabbitOutbox 1,141.1, RabbitWithManualIdempotency 2,942.7. RabbitWithManualIdempotency is the fastest at every size at parallelism 10.
- **Idempotency check replaced:** `IdempotencyBehavior` now does a plain `INSERT` and treats duplicate-key errors 2627/2601 as a duplicate. The PK makes this safe; the `TABLOCKX` MERGE was dropped. About 2,700 msg/s vs about 720 at parallelism 10, small, 5 s. The comparison of strategies and the race test are in `idempotency-strategies.md`. The RabbitWithManualIdempotency rows in `benchmarks-stage-2.md` were re-run with the `INSERT` check and replace the TABLOCKX numbers; the old numbers are kept in `idempotency-strategies.md`.
- **Stage 3:** `benchmarks-stage-3.md`, with charts `benchmarks-stage-3-throughput.svg` (linear) and `-log.svg`. Configurations were renamed: `RabbitWithoutOutbox` is now `RabbitWithManualIdempotency` (older docs keep the old name). A new `RabbitWithoutIdempotency` uses the same RabbitMQ setup (`ReceiveOnly`) with no outbox and no idempotency check, and doesn't need SQL Server. Matrix: all four at parallelism 1/10/100/1000, small, backlog 10, 30 s, Release. At p=1000: RabbitWithoutIdempotency 41,936, RabbitWithManualIdempotency 11,480, SqlAtomic 3,426, RabbitOutbox 2,859 msg/s. The app now truncates every table in the benchmark database before each SQL-backed run (`SqlServerDatabase.TruncateAllTables`). Charts were generated by a throwaway Python script that writes SVG by hand, in the same style as the stage 2 charts.
- **How `--parallelism` works:** `how-concurrency-works.md`, checked against the RabbitMQ 11.2.2 and SQL transport 9.3.0 source. One endpoint and one pump run up to N messages at once. SQL uses a semaphore plus one connection and transaction per message. RabbitMQ uses one consumer channel with `consumerDispatchConcurrency = N`, prefetch 3 × N, and one shared publish channel with publisher confirms.
- **Possible next steps** (not yet requested by the user):
  - repeat runs in a Release build, with a warm-up
  - higher parallelism, for example Octopus's 2 × cores
  - medium messages
