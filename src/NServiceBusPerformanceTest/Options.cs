namespace NServiceBusPerformanceTest;

public enum TransportKind
{
    SqlServer,
    Learning,
}

public enum MessageKind
{
    Small,
    Medium,
    Large,
    All,
}

public sealed record Options(
    TransportKind Transport,
    string? ConnectionString,
    MessageKind Message,
    int Count,
    TimeSpan Timeout)
{
    public const string ConnectionStringEnvironmentVariable = "NSB_SQLSERVER_CONNECTION";

    public const string Usage = $"""
        Usage: NServiceBusPerformanceTest [options]

          -t, --transport <sqlserver|learning>   Transport to use (default: sqlserver)
          -c, --connection-string <value>        SQL Server connection string
                                                 (default: ${ConnectionStringEnvironmentVariable} environment variable)
          -m, --message <small|medium|large|all> Message type(s) to send (default: all)
          -n, --count <number>                   Number of each message type to send (default: 1)
              --timeout <seconds>                Time to wait for all messages to be received (default: 120)
          -h, --help                             Show this help
        """;

    public static Options Parse(string[] args)
    {
        var transport = TransportKind.SqlServer;
        var connectionString = Environment.GetEnvironmentVariable(ConnectionStringEnvironmentVariable);
        var message = MessageKind.All;
        var count = 1;
        var timeout = TimeSpan.FromSeconds(120);

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            string NextValue() => i + 1 < args.Length
                ? args[++i]
                : throw new ArgumentException($"Missing value for {arg}");

            switch (arg)
            {
                case "-t" or "--transport":
                    transport = NextValue().ToLowerInvariant() switch
                    {
                        "sqlserver" or "sql" => TransportKind.SqlServer,
                        "learning" => TransportKind.Learning,
                        var other => throw new ArgumentException($"Unknown transport '{other}'. Expected sqlserver or learning."),
                    };
                    break;
                case "-c" or "--connection-string":
                    connectionString = NextValue();
                    break;
                case "-m" or "--message":
                    var messageValue = NextValue();
                    if (!Enum.TryParse(messageValue, ignoreCase: true, out message) || !Enum.IsDefined(message))
                    {
                        throw new ArgumentException($"Unknown message type '{messageValue}'. Expected small, medium, large or all.");
                    }
                    break;
                case "-n" or "--count":
                    count = int.Parse(NextValue());
                    break;
                case "--timeout":
                    timeout = TimeSpan.FromSeconds(int.Parse(NextValue()));
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{arg}'");
            }
        }

        if (count < 1)
        {
            throw new ArgumentException("--count must be at least 1");
        }

        if (transport == TransportKind.SqlServer && string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ArgumentException(
                $"The SQL Server transport needs a connection string: pass --connection-string or set {ConnectionStringEnvironmentVariable}.");
        }

        return new Options(transport, connectionString, message, count, timeout);
    }
}
