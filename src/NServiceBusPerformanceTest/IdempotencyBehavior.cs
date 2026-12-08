using Microsoft.Data.SqlClient;
using NServiceBus.Pipeline;

namespace NServiceBusPerformanceTest;

// Hand-rolled idempotency for the RabbitWithManualIdempotency mode, which has neither the outbox nor an atomic
// send-with-receive. Before a message reaches its handler, its message ID is inserted into a SQL Server table:
// if the ID is new it's recorded and the message is processed; if it's already there the message is a duplicate
// and is dropped without calling the handler.
//
// Runs before deserialization (physical message stage), so duplicates cost no deserialization work.
public sealed class IdempotencyBehavior(string connectionString) : Behavior<IIncomingPhysicalMessageContext>
{
    // Enlist=false: the insert must never join an ambient transaction, so it auto-commits on its own and its key
    // lock is released before the handler (and its sends) run.
    readonly string insertConnectionString =
        new SqlConnectionStringBuilder(connectionString) { Enlist = false }.ConnectionString;

    public const string TableName = "dbo.ProcessedMessages";

    // A plain insert; the primary key on MessageId is what makes the check safe. SQL Server enforces uniqueness
    // atomically: a concurrent insert of the same ID waits on the first one's key lock, then fails with a
    // duplicate-key error once it commits. No table lock or range lock is needed, so concurrent messages with
    // different IDs don't block each other (the earlier MERGE WITH (TABLOCKX, HOLDLOCK) serialized every check,
    // capping parallelism 10 at ~720 msg/s; this reaches ~2,700 msg/s). The exception only happens for real
    // duplicates, which are rare.
    const string InsertSql = $"INSERT INTO {TableName} (MessageId, ProcessedAtUtc) VALUES (@MessageId, SYSUTCDATETIME());";

    const int UniqueConstraintViolation = 2627;
    const int UniqueIndexViolation = 2601;

    long duplicatesSkipped;

    public long DuplicatesSkipped => Interlocked.Read(ref duplicatesSkipped);

    public override async Task Invoke(IIncomingPhysicalMessageContext context, Func<Task> next)
    {
        if (!await TryRecord(context.MessageId, context.CancellationToken))
        {
            Interlocked.Increment(ref duplicatesSkipped);
            return;
        }

        await next();
    }

    // Returns true if this call recorded the ID (first delivery), false if it was already recorded (duplicate).
    public async Task<bool> TryRecord(string messageId, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(insertConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = InsertSql;
        command.Parameters.Add("@MessageId", System.Data.SqlDbType.NVarChar, 200).Value = messageId;
        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
            return true;
        }
        catch (SqlException ex) when (ex.Number is UniqueConstraintViolation or UniqueIndexViolation)
        {
            return false;
        }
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
