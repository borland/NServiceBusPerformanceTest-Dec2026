using Microsoft.Data.SqlClient;

namespace NServiceBusPerformanceTest;

public static class SqlServerDatabase
{
    // The SQL Server transport's installers create queue tables but not the database itself, so create it if missing.
    public static async Task EnsureExists(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        var database = builder.InitialCatalog;
        if (string.IsNullOrEmpty(database))
        {
            return;
        }

        builder.InitialCatalog = "master";
        await using var connection = new SqlConnection(builder.ConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            IF DB_ID(@name) IS NULL
            BEGIN
                DECLARE @sql nvarchar(max) = N'CREATE DATABASE ' + QUOTENAME(@name);
                EXEC (@sql);
            END
            """;
        command.Parameters.AddWithValue("@name", database);
        await command.ExecuteNonQueryAsync();
    }

    // Empties every user table in the benchmark database: the queue tables, the outbox table and
    // dbo.ProcessedMessages. Run before each benchmark so every run starts from the same empty data set, instead of
    // tables that grow across runs. The database is used only by this benchmark. Tables that don't exist yet (first
    // run) are created later by the installers, so they're already empty.
    public static async Task<int> TruncateAllTables(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @sql nvarchar(max) = N'';
            SELECT @sql += N'TRUNCATE TABLE ' + QUOTENAME(SCHEMA_NAME(schema_id)) + N'.' + QUOTENAME(name) + N';'
            FROM sys.tables
            WHERE is_ms_shipped = 0;
            EXEC (@sql);
            SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped = 0;
            """;
        return (int)(await command.ExecuteScalarAsync() ?? 0);
    }
}
