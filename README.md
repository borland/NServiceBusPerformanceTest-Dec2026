# NServiceBus Performance Test

## Description

This application is a .NET 10 command line application. It uses NServiceBus to send and receive messages.

The application has one NServiceBus endpoint. The endpoint sends messages to itself. The endpoint then receives the messages.

The application stops when the endpoint receives all of the messages. The application also stops when the timeout occurs.

## Message types

The application has three message types:

| Message type | Contents | Approximate size as JSON |
|---|---|---|
| Small | Five basic properties | 160 bytes |
| Medium | An order with a customer, two addresses and 12 order lines | 4 KB |
| Large | A catalog with 10 sections and 120 items | 100 KB |

At start, the application shows the size of each message type as JSON.

The application uses the same contents for each message every time. The contents change only if you change the code.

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

> **CAUTION:** Messages from a previous run can stay in the queue tables. The application counts these messages as received. To get correct results, make sure that each run receives all of its messages.

## Prerequisites

- .NET 10 SDK.
- For the SQL Server transport, a SQL Server that you can connect to.

## Start the application

### Start with the SQL Server transport

1. Set the `NSB_SQLSERVER_CONNECTION` environment variable to the connection string:

   ```sh
   export NSB_SQLSERVER_CONNECTION='Server=localhost;Database=NServiceBusPerfTest;User Id=sa;Password=<password>;TrustServerCertificate=true'
   ```

2. Start the application from the root folder of the repository:

   ```sh
   dotnet run --project src/NServiceBusPerformanceTest -- --count 5
   ```

You can also give the connection string with the `--connection-string` option. This option overrides the environment variable.

### Start with the learning transport

1. Start the application from the root folder of the repository:

   ```sh
   dotnet run --project src/NServiceBusPerformanceTest -- --transport learning --count 5
   ```

## Options

| Option | Values | Default | Description |
|---|---|---|---|
| `-t`, `--transport` | `sqlserver`, `learning` | `sqlserver` | The transport to use. |
| `-c`, `--connection-string` | A connection string | `NSB_SQLSERVER_CONNECTION` | The SQL Server connection string. The SQL Server transport must have a connection string. |
| `-m`, `--message` | `small`, `medium`, `large`, `all` | `all` | The message type to send. |
| `-n`, `--count` | A number, 1 or more | `1` | The number of messages to send for each message type. |
| `--timeout` | A number of seconds | `120` | The maximum time to wait for all of the messages. |
| `-h`, `--help` | | | Shows the options. |

## Results

The application shows these items:

- The time to send all of the messages.
- The time to send and receive all of the messages.

The application also shows one line for each message that it receives.

The exit codes are:

| Exit code | Meaning |
|---|---|
| 0 | The endpoint received all of the messages. |
| 1 | An option is not correct. |
| 2 | The timeout occurred before the endpoint received all of the messages. |
