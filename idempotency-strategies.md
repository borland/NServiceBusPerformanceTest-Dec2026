# Idempotency strategies for RabbitWithoutOutbox

The `RabbitWithoutOutbox` mode has no outbox. A hand-rolled check in `IdempotencyBehavior.cs` stops a message from being processed twice. Before the handler runs, the check records the message ID in `dbo.ProcessedMessages`. If the ID is already there, the message is a duplicate and the handler is skipped.

The first version of the check used `MERGE ... WITH (TABLOCKX, HOLDLOCK)`. At parallelism 10 it capped the mode at about 720 msg/s (see `benchmarks-stage-2.md`). This file records how alternative checks were compared, and why the current one was chosen.

## The question

Is the `TABLOCKX` necessary?

No. The table has a primary key on `MessageId`, and SQL Server enforces uniqueness atomically. A table lock adds no safety. It only makes every check wait for the one before it.

## Candidates

All candidates run one auto-committed statement on their own connection (`Enlist=false`), before the handler.

| Strategy | SQL | Duplicate detected by | Locks |
|---|---|---|---|
| `tablockx` (original) | `MERGE ... WITH (TABLOCKX, HOLDLOCK)`, insert when not matched | 0 rows affected | Exclusive table lock for the statement |
| `merge-holdlock` | The same `MERGE`, with `HOLDLOCK` only | 0 rows affected | Key-range locks (serializable) |
| `insert-catch` | Plain `INSERT` | Duplicate-key error 2627 or 2601, caught | Key lock on the new row |
| `insert-ignoredup` | Plain `INSERT` into a table whose PK has `IGNORE_DUP_KEY = ON` | 0 rows affected, no error | Key lock on the new row |
| `none` | No check | — | — |

`none` isn't safe. It was run only to show the ceiling.

## Safety test

A race test (a file-based C# app that calls the real check method) did this for each strategy:

1. It made a new message ID.
2. It started 20 concurrent claims of that ID at the same moment.
3. It checked that exactly one claim won.
4. It claimed the ID once more, and checked that the claim was rejected as a duplicate.

It did 200 rounds for each strategy.

| Strategy | Unsafe rounds | SQL errors |
|---|---|---|
| `tablockx` | 0 | 0 |
| `merge-holdlock` | 0 | 0 |
| `insert-catch` | 0 | 0 |
| `insert-ignoredup` | 0 | 0 |

All four strategies are safe.

**Why `insert-catch` is safe:** when two inserts of the same ID race, the second one waits on the first one's key lock. When the first commits, the second fails with a duplicate-key error. If the first rolls back, the second succeeds. In both cases exactly one insert wins.

## Throughput

**Settings:** RabbitWithoutOutbox, small message, parallelism 10, backlog 10, 5 s, Release build. Each strategy ran twice, interleaved, one run at a time. The code was commit `d750f6e` plus the experimental strategies (since removed).

| Strategy | Run 1 | Run 2 | Mean msg/s | × `tablockx` |
|---|---|---|---|---|
| `tablockx` | 721.2 | 710.6 | 716 | 1.0 |
| `merge-holdlock` | 2,645.0 | 2,403.4 | 2,524 | 3.5 |
| **`insert-catch`** | 2,783.6 | 2,700.4 | **2,742** | **3.8** |
| `insert-ignoredup` | 2,721.6 | 2,675.4 | 2,699 | 3.8 |
| `none` (unsafe; ceiling) | 6,579.4 | 6,585.6 | 6,583 | 9.2 |

**Notes:**

- **No errors:** every run completed and drained, with no deadlocks, no retries and 0 duplicates skipped. The benchmark sends no real duplicates.
- **Table sizes differ:** `insert-ignoredup` used a new, nearly empty table (`dbo.ProcessedMessagesIgnoreDup`). The other strategies used `dbo.ProcessedMessages`, which already held the IDs from all earlier runs. This could favour `insert-ignoredup` slightly. It was still not faster than `insert-catch`.

## Findings

1. **The table lock was the bottleneck.** Removing it raised the rate about 3.5–3.8×.
2. **`insert-catch` and `insert-ignoredup` were level.** The difference (about 2%) is within run-to-run variance.
3. **`merge-holdlock` was the slowest of the safe alternatives, and varied the most.** It takes serializable key-range locks. When concurrent inserts fall in the same key gap, they block each other, and they can deadlock. There were no deadlocks in these runs.
4. **The check still costs more than half the throughput.** It adds a SQL round trip and a connection open from the pool to every message: 2,742 msg/s against 6,583 with no check.

## Decision: `insert-catch`

`IdempotencyBehavior` now uses `insert-catch`. The reasons:

- It was the fastest, by a margin within variance.
- It's the simplest SQL, and needs no special index option. With `insert-ignoredup`, safety depends on `IGNORE_DUP_KEY` staying on the index. If someone recreates the table without it, duplicates turn into errors and retries.
- It takes no range locks, so it can't deadlock the way `merge-holdlock` can.
- An exception is thrown only for a real duplicate, which is rare, so its cost doesn't matter.

**Check of the final code:** after the experimental strategies were removed, the final `IdempotencyBehavior` was tested again:

- **Race test:** 200 rounds of 20 concurrent claims gave 0 unsafe rounds and 0 SQL errors.
- **Throughput:** two sequential runs with the same settings gave 2,628.0 and 2,627.6 msg/s, with 0 duplicates skipped. That's slightly below the experiment's 2,742 mean, which is within what 5 s runs have varied by.

**Known limit:** the ID is recorded before the handler runs, and not in a transaction with the handler's sends. If the handler fails after the ID is recorded, the retry looks like a duplicate and is skipped. That's acceptable for this benchmark, which measures only the cost of the check. A production check would need the record and the sends to commit together, or the record to be removed when the handler fails.

## Full stage 2 runs: before and after

The RabbitWithoutOutbox rows of the stage 2 matrix (backlog 10, 15 s, Release, single runs) were run with both checks. `benchmarks-stage-2.md` now shows only the `insert-catch` numbers.

| Parallelism | Message | `tablockx` msg/s | `insert-catch` msg/s |
|---|---|---|---|
| 1 | Small | 497.5 | 457.9 |
| 1 | Medium | 459.7 | 472.9 |
| 1 | Large | 200.3 | 170.1 |
| 10 | Small | 718.9 | 2,942.7 |
| 10 | Medium | 676.3 | 2,432.9 |
| 10 | Large | 657.4 | 1,821.3 |

At parallelism 1 there's no contention, so the two checks are about level; the differences are within single-run variance. At parallelism 10, `insert-catch` is 2.8–4.1× faster.

## Possible next steps

- Reduce the cost per message: for example, keep the check on a connection that is already open, or batch the IDs.
- Drop `dbo.ProcessedMessagesIgnoreDup` from the database. It was left behind by the experiment.
