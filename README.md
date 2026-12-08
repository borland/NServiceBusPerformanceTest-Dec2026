# NServiceBus Performance Test

## Description

This application is a .NET 10 command line benchmark. It measures the speed of NServiceBus when it sends and receives messages.

The application has one NServiceBus endpoint. The endpoint sends messages to itself and receives them.

The benchmark runs for a specified duration. At the end, the application shows the number of messages that the endpoint processed. It also shows the number of messages processed each second.

## Message sizes

You can select one of three message sizes:

| Message size | Contents | Approximate size as JSON |
|---|---|---|
| Small | Five basic properties | 160 bytes |
| Medium | An order with a customer, two addresses and 12 order lines | 4 KB |
| Large | A catalog with 10 sections and 120 items | 100 KB |

At start, the application shows the size of the message as JSON.

## How the benchmark works

1. At start, the endpoint sends a set number of messages to itself. This number is the parallelism plus the backlog.
2. When the endpoint processes a message, it sends one new message to itself. Thus the number of messages stays the same.
3. The endpoint processes a maximum number of messages at the same time. This number is the parallelism.
4. When the duration ends, the endpoint stops the new messages. It then processes the remaining messages. The application does not count these messages.

The backlog is the number of messages that wait in the queue. A backlog of 0 or more is permitted.

With a backlog of 0, the queue is frequently empty. Each time the SQL Server transport finds an empty queue, it waits before it looks again. This wait decreases the result. With a backlog, the queue is not empty, and the transport does not wait.

The SQL Server transport waits 100 ms before it looks at an empty queue again. Octopus Server uses the same value.

Each run puts a run identifier on its messages. If the queue contains messages from a previous run, the endpoint removes them. The application does not count these messages.

## Transports

The application can use five transports. Use the `--transport` option to select one:

| Value | Transport | Transaction mode | Outbox |
|---|---|---|---|
| `SqlAtomic` | SQL Server. This is the default. | `SendsAtomicWithReceive` | No |
| `RabbitOutbox` | RabbitMQ, with quorum queues | `ReceiveOnly` | Yes. The outbox is in SQL Server. |
| `RabbitWithManualIdempotency` | RabbitMQ, with quorum queues | `ReceiveOnly` | No. The application does an idempotency check. |
| `RabbitWithoutIdempotency` | RabbitMQ, with quorum queues | `ReceiveOnly` | No. The application does no idempotency check. |
| `learning` | Learning. This transport keeps the messages in files in the `.learningtransport` folder. It does not need a server. | `SendsAtomicWithReceive` | No |

The `RabbitOutbox` transport uses the NServiceBus outbox. The outbox prevents duplicate messages. The outbox keeps its data in a table in the SQL Server database. Thus `RabbitOutbox` needs a RabbitMQ server and a SQL Server.

The `RabbitWithoutIdempotency` transport does not prevent duplicate messages. If RabbitMQ sends a message again, the endpoint processes it again. Use this transport only to measure RabbitMQ without an outbox or an idempotency check. It does not need a SQL Server.

### Idempotency check for RabbitWithManualIdempotency

The `RabbitWithManualIdempotency` transport does not use the outbox. Thus the application prevents duplicate messages itself:

1. At start, the application creates the `dbo.ProcessedMessages` table, if it does not exist.
2. Before the endpoint processes a message, the application adds the message ID to the table. It uses an `INSERT` statement. The primary key on the message ID prevents two rows with the same ID.
3. If the `INSERT` fails because the message ID is already in the table, the message is a duplicate. The endpoint does not process it.

The benchmark does not send duplicate messages. Thus the result shows the cost of the check. At the end, the application shows the number of duplicates that it skipped.

The `SqlAtomic`, `RabbitOutbox` and `RabbitWithoutIdempotency` transports do not do this check.

> **NOTE:** The table keeps a row for each message. The application does not delete rows. To remove the rows, drop the table. The application creates it again at the next start.

## SQL Server database

The `SqlAtomic` transport keeps the messages in tables in a SQL Server database. The `RabbitOutbox` transport keeps the outbox in a table in a SQL Server database. The `RabbitWithManualIdempotency` transport keeps the IDs of the processed messages in a table in a SQL Server database.

When the application starts, it connects to the `master` database. If the database in the connection string does not exist, the application creates it.

Before each run, the application deletes all rows in all tables in the database. Thus each run starts with empty tables. Use a database that only this application uses.

Then the endpoint creates its tables in the database. If the tables exist, the endpoint uses them.

The SQL Server login must have permission to create databases and tables.

> **CAUTION:** Do not run two benchmarks at the same time on the same database. The two benchmarks use the same queue. Thus the results are not correct.

## Prerequisites

- .NET 10 SDK.
- For the `SqlAtomic`, `RabbitOutbox` and `RabbitWithManualIdempotency` transports, a SQL Server that you can connect to.
- For the `RabbitOutbox`, `RabbitWithManualIdempotency` and `RabbitWithoutIdempotency` transports, a RabbitMQ server. You can use Docker to start a RabbitMQ server. Refer to [Start a RabbitMQ server in Docker](#start-a-rabbitmq-server-in-docker).

## Start a RabbitMQ server in Docker

1. Start the RabbitMQ container:

   ```sh
   docker run -d --name rabbitmq -p 5672:5672 -p 15672:15672 rabbitmq:4-management
   ```

2. Wait approximately 10 seconds. RabbitMQ must start before you start the benchmark.

The user name is `guest` and the password is `guest`. The application uses these values by default.

To see the queues, open the management UI at <http://localhost:15672>.

To stop the container:

```sh
docker stop rabbitmq
```

To start the container again:

```sh
docker start rabbitmq
```

To remove the container and its queues:

```sh
docker rm -f rabbitmq
```

## Start the benchmark

### Start with the SqlAtomic transport

1. Set the `NSB_SQLSERVER_CONNECTION` environment variable to the connection string:

   ```sh
   export NSB_SQLSERVER_CONNECTION='Server=localhost;Database=NServiceBusPerfTest;User Id=sa;Password=<password>;TrustServerCertificate=true'
   ```

2. Start the benchmark from the root folder of the repository:

   ```sh
   dotnet run --project src/NServiceBusPerformanceTest -- --message small --parallelism 1 --duration 20
   ```

You can also give the connection string with the `--connection-string` option. This option overrides the environment variable.

### Start with a RabbitMQ transport

1. Make sure that the RabbitMQ server runs. Refer to [Start a RabbitMQ server in Docker](#start-a-rabbitmq-server-in-docker).

2. Set the `NSB_SQLSERVER_CONNECTION` environment variable to the connection string. The outbox and the idempotency check use this database. The `RabbitWithoutIdempotency` transport does not use it:

   ```sh
   export NSB_SQLSERVER_CONNECTION='Server=localhost;Database=NServiceBusPerfTest;User Id=sa;Password=<password>;TrustServerCertificate=true'
   ```

3. Start the benchmark from the root folder of the repository:

   ```sh
   dotnet run --project src/NServiceBusPerformanceTest -- --transport RabbitOutbox --message small --parallelism 1 --duration 5
   ```

   To use the transport without the outbox, use `--transport RabbitWithManualIdempotency`. To use the transport without the outbox and without the idempotency check, use `--transport RabbitWithoutIdempotency`.

The default RabbitMQ connection string is `host=localhost;username=guest;password=guest`. To use a different RabbitMQ server, set the `NSB_RABBITMQ_CONNECTION` environment variable or use the `--rabbitmq-connection-string` option.

### Start with the learning transport

1. Start the benchmark from the root folder of the repository:

   ```sh
   dotnet run --project src/NServiceBusPerformanceTest -- --transport learning --duration 20
   ```

## Options

| Option | Values | Default | Description |
|---|---|---|---|
| `-t`, `--transport` | `SqlAtomic`, `RabbitOutbox`, `RabbitWithManualIdempotency`, `RabbitWithoutIdempotency`, `learning` | `SqlAtomic` | The transport to use. The values are not case-sensitive. |
| `-c`, `--connection-string` | A connection string | `NSB_SQLSERVER_CONNECTION` | The SQL Server connection string. The `SqlAtomic`, `RabbitOutbox` and `RabbitWithManualIdempotency` transports must have a connection string. |
| `-r`, `--rabbitmq-connection-string` | A connection string | `NSB_RABBITMQ_CONNECTION`, else `host=localhost;username=guest;password=guest` | The RabbitMQ connection string. Only the `RabbitOutbox`, `RabbitWithManualIdempotency` and `RabbitWithoutIdempotency` transports use it. |
| `-m`, `--message` | `small`, `medium`, `large` | `small` | The message size to send. |
| `-d`, `--duration` | A number of seconds, 1 or more | `30` | The duration of the benchmark. |
| `-p`, `--parallelism` | A number, 1 or more | `1` | The maximum number of messages to process at the same time. |
| `-b`, `--backlog` | A number, 0 or more | `0` | The number of messages that wait in the queue. |
| `-h`, `--help` | | | Shows the options. |

## Results

At the end, the application shows these items:

- The number of messages processed.
- The duration.
- The number of messages processed each second.

For the `RabbitWithManualIdempotency` transport, the application also shows the number of duplicate messages that it skipped.

If the endpoint removed messages from a previous run, the application shows the number of these messages.

If the remaining messages do not finish in 30 seconds after the duration ends, the application shows a warning.

The exit codes are:

| Exit code | Meaning |
|---|---|
| 0 | The benchmark completed. |
| 1 | An option is not correct. |
