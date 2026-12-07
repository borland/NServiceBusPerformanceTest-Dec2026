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
}

public sealed record Options(
    TransportKind Transport,
    string? ConnectionString,
    MessageKind Message,
    TimeSpan Duration,
    int Parallelism,
    int Backlog)
{
    public const string ConnectionStringEnvironmentVariable = "NSB_SQLSERVER_CONNECTION";

    public const string Usage = $"""
        Usage: NServiceBusPerformanceTest [options]

          -t, --transport <sqlserver|learning>   Transport to use (default: sqlserver)
          -c, --connection-string <value>        SQL Server connection string
                                                 (default: ${ConnectionStringEnvironmentVariable} environment variable)
          -m, --message <small|medium|large>     Message size to send (default: small)
          -d, --duration <seconds>               How long to run the benchmark for (default: 30)
          -p, --parallelism <number>             Number of messages in flight at once (default: 1)
          -b, --backlog <number>                 Extra messages kept waiting in the queue (default: 0)
          -h, --help                             Show this help
        """;

    public static Options Parse(string[] args)
    {
        var transport = TransportKind.SqlServer;
        var connectionString = Environment.GetEnvironmentVariable(ConnectionStringEnvironmentVariable);
        var message = MessageKind.Small;
        var durationSeconds = 30;
        var parallelism = 1;
        var backlog = 0;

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
                        throw new ArgumentException($"Unknown message size '{messageValue}'. Expected small, medium or large.");
                    }
                    break;
                case "-d" or "--duration":
                    durationSeconds = int.Parse(NextValue());
                    break;
                case "-p" or "--parallelism":
                    parallelism = int.Parse(NextValue());
                    break;
                case "-b" or "--backlog":
                    backlog = int.Parse(NextValue());
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{arg}'");
            }
        }

        if (durationSeconds < 1)
        {
            throw new ArgumentException("--duration must be at least 1 second");
        }

        if (parallelism < 1)
        {
            throw new ArgumentException("--parallelism must be at least 1");
        }

        if (backlog < 0)
        {
            throw new ArgumentException("--backlog must be 0 or more");
        }

        if (transport == TransportKind.SqlServer && string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ArgumentException(
                $"The SQL Server transport needs a connection string: pass --connection-string or set {ConnectionStringEnvironmentVariable}.");
        }

        return new Options(transport, connectionString, message, TimeSpan.FromSeconds(durationSeconds), parallelism, backlog);
    }
}
