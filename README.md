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

The application can use two transports:

- **SQL Server.** This is the default transport.
- **Learning.** This transport keeps the messages in files on the local disk. It does not need a server. The files are in the `.learningtransport` folder.

For the two transports, the transaction mode is `SendsAtomicWithReceive`.

## SQL Server database

The SQL Server transport keeps the messages in tables in a SQL Server database.

When the application starts, it connects to the `master` database. If the database in the connection string does not exist, the application creates it.

Then the endpoint creates its queue tables in the database. If the tables exist, the endpoint uses them.

The SQL Server login must have permission to create databases and tables.

> **CAUTION:** Do not run two benchmarks at the same time on the same database. The two benchmarks use the same queue. Thus the results are not correct.

## Prerequisites

- .NET 10 SDK.
- For the SQL Server transport, a SQL Server that you can connect to.

## Start the benchmark

### Start with the SQL Server transport

1. Set the `NSB_SQLSERVER_CONNECTION` environment variable to the connection string:

   ```sh
   export NSB_SQLSERVER_CONNECTION='Server=localhost;Database=NServiceBusPerfTest;User Id=sa;Password=<password>;TrustServerCertificate=true'
   ```

2. Start the benchmark from the root folder of the repository:

   ```sh
   dotnet run --project src/NServiceBusPerformanceTest -- --message small --parallelism 1 --duration 20
   ```

You can also give the connection string with the `--connection-string` option. This option overrides the environment variable.

### Start with the learning transport

1. Start the benchmark from the root folder of the repository:

   ```sh
   dotnet run --project src/NServiceBusPerformanceTest -- --transport learning --duration 20
   ```

## Options

| Option | Values | Default | Description |
|---|---|---|---|
| `-t`, `--transport` | `sqlserver`, `learning` | `sqlserver` | The transport to use. |
| `-c`, `--connection-string` | A connection string | `NSB_SQLSERVER_CONNECTION` | The SQL Server connection string. The SQL Server transport must have a connection string. |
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

If the endpoint removed messages from a previous run, the application shows the number of these messages.

If the remaining messages do not finish in 30 seconds after the duration ends, the application shows a warning.

The exit codes are:

| Exit code | Meaning |
|---|---|
| 0 | The benchmark completed. |
| 1 | An option is not correct. |
