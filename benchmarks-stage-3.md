# Benchmarks: stage 3

Stage 3 adds the `RabbitWithoutIdempotency` configuration to the configurations from stage 2. The environment and the method are the same as in stage 2. Refer to `benchmarks-stage-2.md`.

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
