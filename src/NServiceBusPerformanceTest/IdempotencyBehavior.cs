using Microsoft.Data.SqlClient;
using NServiceBus.Pipeline;

namespace NServiceBusPerformanceTest;

// Hand-rolled idempotency for the RabbitWithoutOutbox mode, which has neither the outbox nor an atomic
// send-with-receive. Before a message reaches its handler, its message ID is upserted into a SQL Server table:
// if the ID is new it's recorded and the message is processed; if it's already there the message is a duplicate
// and is dropped without calling the handler.
//
// Runs before deserialization (physical message stage), so duplicates cost no deserialization work.
public sealed class IdempotencyBehavior(string connectionString) : Behavior<IIncomingPhysicalMessageContext>
{
    // Enlist=false: the upsert must never join an ambient transaction, so its table lock is held only for the
    // single auto-committed MERGE statement and is released before the handler (and its sends) run.
    readonly string upsertConnectionString =
        new SqlConnectionStringBuilder(connectionString) { Enlist = false }.ConnectionString;

    public const string TableName = "dbo.ProcessedMessages";

    // TABLOCKX rather than TABLOCK: TABLOCK takes a shared table lock, so two concurrent upserts can both hold it
    // and then deadlock converting to exclusive for the insert. HOLDLOCK keeps the lock to the end of the
    // statement so the existence check and the insert are atomic. The statement runs in its own autocommit
    // transaction, so the exclusive lock covers only this check, not the message processing.
    const string UpsertSql = $"""
        MERGE {TableName} WITH (TABLOCKX, HOLDLOCK) AS target
        USING (VALUES (@MessageId)) AS source (MessageId)
            ON target.MessageId = source.MessageId
        WHEN NOT MATCHED THEN
            INSERT (MessageId, ProcessedAtUtc) VALUES (source.MessageId, SYSUTCDATETIME());
        """;

    long duplicatesSkipped;

    public long DuplicatesSkipped => Interlocked.Read(ref duplicatesSkipped);

    public override async Task Invoke(IIncomingPhysicalMessageContext context, Func<Task> next)
    {
        bool isFirstTime;
        await using (var connection = new SqlConnection(upsertConnectionString))
        {
            await connection.OpenAsync(context.CancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = UpsertSql;
            command.Parameters.Add("@MessageId", System.Data.SqlDbType.NVarChar, 200).Value = context.MessageId;
            isFirstTime = await command.ExecuteNonQueryAsync(context.CancellationToken) == 1;
        }

        if (!isFirstTime)
        {
            Interlocked.Increment(ref duplicatesSkipped);
            return;
        }

        await next();
    }

    // Scaffolding: creates the table that records processed message IDs, if it doesn't exist.
    public static async Task EnsureTableExists(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            IF OBJECT_ID(N'{TableName}', N'U') IS NULL
            BEGIN
                CREATE TABLE {TableName} (
                    MessageId nvarchar(200) NOT NULL CONSTRAINT PK_ProcessedMessages PRIMARY KEY CLUSTERED,
                    ProcessedAtUtc datetime2 NOT NULL
                );
            END
            """;
        await command.ExecuteNonQueryAsync();
    }
}
