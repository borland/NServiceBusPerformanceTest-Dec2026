# How concurrency works

What `--parallelism N` does, and how each transport turns it into concurrent message processing. Checked against the transport source at the versions the benchmark uses:

- NServiceBus.RabbitMQ 11.2.2: https://github.com/Particular/NServiceBus.RabbitMQ/tree/11.2.2
- NServiceBus.Transport.SqlServer 9.3.0: https://github.com/Particular/NServiceBus.SqlServer/tree/9.3.0

File references below are relative to `src/` in those repos.

## Summary

There is **one process, one endpoint, one input queue and one message pump**. `--parallelism N` lets that one pump run up to N messages through the handler pipeline at the same time, each as its own async task on the thread pool. It isn't several endpoint instances competing for the queue, and it isn't a thread per message.

`--parallelism N` sets two things in the benchmark:

1. `LimitMessageProcessingConcurrencyTo(N)` (`Program.cs`). NServiceBus passes this to the transport's message pump as `PushRuntimeSettings.MaxConcurrency`.
2. The number of messages in flight. `Benchmark.Start` seeds `N + backlog` messages, and each handled message sends one replacement. So the pump always has N messages to work on and `backlog` more waiting.

## SQL Server transport (`SqlAtomic`)

There is one receive loop per queue. A `SemaphoreSlim(MaxConcurrency)` caps the number of messages being processed (`NServiceBus.Transport.Sql.Shared/Receiving/MessageReceiver.cs`, around line 68).

Each turn of the receive loop (`MessageReceiver.cs`, around lines 175-220):

1. **Peek.** On its own connection, the peeker runs a `READPAST, READCOMMITTEDLOCK` query. The query estimates how many committed messages wait after the receive cursor, using the `RowVersion` span (`SqlServerConstants.PeekText`). If the count is 0, the loop waits `QueuePeeker.Delay` (100 ms here, as in Octopus) and peeks again. This is the delay that capped backlog-0 runs in stage 1.
2. **Fan out.** For each message the peek counted, the loop waits on the semaphore, then starts a processing task and doesn't wait for it to finish. Because of the semaphore, no more than N tasks run at once. The peek count isn't otherwise limited; the 9.3.0 docs for `MaxRecordsToPeek` say the setting does nothing now.
3. **Wait for the receives, not the handlers.** A countdown latch makes the loop wait until every task it started has finished its *receive query*, not its handler (`ReceiveAttempt.cs` signals the latch right after `TryReceive`). Then the loop peeks again while the handlers keep running. If any receive comes back empty, the batch stops early.

Each processing task (`ProcessWithNativeTransaction.cs`, for `SendsAtomicWithReceive`):

1. Opens **its own connection** and begins **its own transaction**.
2. Receives one message: `WITH message AS (SELECT TOP(1) * ... WITH (UPDLOCK, READPAST, ROWLOCK) ...) DELETE FROM message OUTPUT ...` (`SqlServerConstants.ReceiveText`). `READPAST` lets concurrent tasks skip rows that other tasks have locked.
3. Runs the handler pipeline. The outgoing sends are `INSERT`s on the same connection and transaction.
4. Commits. The receive (delete) and the sends become visible together.

**At parallelism N, there are up to N SQL connections and N open transactions at once, plus the peeker's connection.** Each message costs one transaction. Throughput can't scale past what SQL Server can do with N concurrent short transactions on one queue table.

## RabbitMQ transport (`RabbitOutbox`, `RabbitWithManualIdempotency`, `RabbitWithoutIdempotency`)

### Receiving

The pump opens **one AMQP connection** for receiving, with **one channel** and **one consumer** on the input queue (`NServiceBus.Transport.RabbitMQ/Receiving/MessagePump.cs`, `ConnectToBroker`, around lines 136-162):

- **Prefetch:** `BasicQos(prefetchCount: 3 × MaxConcurrency)`. The default `PrefetchCountCalculation` is `maxConcurrency => 3 * maxConcurrency` (`RabbitMQTransport.cs`, around line 118). If the result is lower than the concurrency, the concurrency is used instead. The broker pushes up to this many unacked messages to the consumer.
- **Concurrency:** the channel is created with `consumerDispatchConcurrency: MaxConcurrency`. The RabbitMQ.Client dispatcher invokes the consumer's `ReceivedAsync` handler for up to N deliveries at once. There's no NServiceBus semaphore here; the client library's dispatcher sets the limit.
- **Ack:** each delivery runs the full pipeline (`Process`, around lines 433-530), then calls `BasicAck` for that single delivery tag (`multiple: false`). If the pipeline throws, the message is rejected and requeued. The ack always comes *after* the handler finishes, in every mode the transport supports.

At parallelism 1, the broker still has 3 messages prefetched to the client (1 being processed, 2 buffered), so the next message is already local when the handler finishes. RabbitMQ shows the buffered messages as "unacked", not "ready".

### Sending

Outgoing messages don't use the receive channel. They go through a `ChannelProvider` that keeps **a second AMQP connection with one shared publish channel** (`Connection/ChannelProvider.cs`, `GetPublishChannel`). That channel has publisher confirms and confirm tracking enabled (`Connection/ConfirmsAwareChannel.cs`, around line 21). Each send waits for the broker to confirm it. All N concurrent messages publish through that one channel.

### What each RabbitMQ configuration adds per message

| Configuration | Extra per-message work | Extra connections at parallelism N |
|---|---|---|
| `RabbitWithoutIdempotency` | None. Receive, handler, publish (with confirm), ack. | None |
| `RabbitWithManualIdempotency` | One autocommit `INSERT` into `dbo.ProcessedMessages` before the handler (`IdempotencyBehavior.cs`) | Up to N SQL connections from the pool, each held for one statement |
| `RabbitOutbox` | NServiceBus outbox (SQL persistence): a SQL transaction that checks for and stores the outbox record and the outgoing messages. After the commit, the messages are dispatched and the record is marked as dispatched | Up to N SQL connections and transactions |

The outbox steps come from NServiceBus core and SQL persistence. I didn't check them in this pass; they're the documented outbox behaviour, and they match the about 2.3× gap between `RabbitOutbox` and `RabbitWithManualIdempotency` at parallelism 1 in stage 2.

## What this means for the benchmark

- **At parallelism 1,** each configuration runs one message at a time, so throughput is about 1 / (per-message latency). The numbers measure round trips: a SQL transaction for `SqlAtomic`; publish-confirm plus ack for RabbitMQ; plus one SQL round trip (manual idempotency) or several (outbox).
- **At parallelism N,** those round trips overlap. Throughput then depends on what's shared:
  - For `SqlAtomic`, the queue table and the SQL Server.
  - For the RabbitMQ configurations, the single receive channel and the single publish channel.
  - For `RabbitOutbox` and `RabbitWithManualIdempotency`, also the SQL Server.

  This is why the old `TABLOCKX` idempotency check hurt so much at parallelism 10: it serialized the one step that would otherwise overlap (see `idempotency-strategies.md`).
- **Backlog:** for SQL, the backlog keeps the peek from returning 0 and triggering the peek delay. For RabbitMQ, the broker pushes messages to the consumer instead of the consumer polling, so the backlog mostly keeps the prefetch buffer full.
