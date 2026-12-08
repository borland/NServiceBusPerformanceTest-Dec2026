namespace NServiceBusPerformanceTest;

public enum TransportKind
{
    // SQL Server transport in SendsAtomicWithReceive mode. No outbox.
    SqlAtomic,

    // RabbitMQ transport in ReceiveOnly mode, with the NServiceBus outbox stored in SQL Server (SQL persistence).
    RabbitOutbox,

    // RabbitMQ transport in ReceiveOnly mode, without the outbox. The app does its own idempotency check against a
    // SQL Server table (see IdempotencyBehavior).
    RabbitWithManualIdempotency,

    // RabbitMQ transport in ReceiveOnly mode, with no outbox and no idempotency check: each message goes straight to
    // its handler. A redelivered message would be handled again. No SQL Server needed.
    RabbitWithoutIdempotency,

    // File-based learning transport. No server needed.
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
    string RabbitMqConnectionString,
    MessageKind Message,
    TimeSpan Duration,
    int Parallelism,
    int Backlog)
{
    public const string ConnectionStringEnvironmentVariable = "NSB_SQLSERVER_CONNECTION";
    public const string RabbitMqConnectionStringEnvironmentVariable = "NSB_RABBITMQ_CONNECTION";
    public const string DefaultRabbitMqConnectionString = "host=localhost;username=guest;password=guest";

    public bool NeedsSqlServer => RequiresSqlServer(Transport);

    static bool RequiresSqlServer(TransportKind transport) =>
        transport is TransportKind.SqlAtomic or TransportKind.RabbitOutbox or TransportKind.RabbitWithManualIdempotency;

    public const string Usage = $"""
        Usage: NServiceBusPerformanceTest [options]

          -t, --transport <SqlAtomic|RabbitOutbox|RabbitWithManualIdempotency|RabbitWithoutIdempotency|learning>
                                                 Transport to use (default: SqlAtomic)
          -c, --connection-string <value>        SQL Server connection string, for SqlAtomic, RabbitOutbox
                                                 and RabbitWithManualIdempotency
                                                 (default: ${ConnectionStringEnvironmentVariable} environment variable)
          -r, --rabbitmq-connection-string <value>
                                                 RabbitMQ connection string, for RabbitOutbox,
                                                 RabbitWithManualIdempotency and RabbitWithoutIdempotency
                                                 (default: ${RabbitMqConnectionStringEnvironmentVariable} environment variable,
                                                 else {DefaultRabbitMqConnectionString})
          -m, --message <small|medium|large>     Message size to send (default: small)
          -d, --duration <seconds>               How long to run the benchmark for (default: 30)
          -p, --parallelism <number>             Number of messages in flight at once (default: 1)
          -b, --backlog <number>                 Extra messages kept waiting in the queue (default: 0)
          -h, --help                             Show this help
        """;

    public static Options Parse(string[] args)
    {
        var transport = TransportKind.SqlAtomic;
        var connectionString = Environment.GetEnvironmentVariable(ConnectionStringEnvironmentVariable);
        var rabbitMqConnectionString = Environment.GetEnvironmentVariable(RabbitMqConnectionStringEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(rabbitMqConnectionString))
        {
            rabbitMqConnectionString = DefaultRabbitMqConnectionString;
        }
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
                        "sqlatomic" => TransportKind.SqlAtomic,
                        "rabbitoutbox" => TransportKind.RabbitOutbox,
                        "rabbitwithmanualidempotency" => TransportKind.RabbitWithManualIdempotency,
                        "rabbitwithoutidempotency" => TransportKind.RabbitWithoutIdempotency,
                        "learning" => TransportKind.Learning,
                        _ => throw new ArgumentException(
                            $"Unknown transport '{args[i]}'. Expected SqlAtomic, RabbitOutbox, RabbitWithManualIdempotency, RabbitWithoutIdempotency or learning."),
                    };
                    break;
                case "-c" or "--connection-string":
                    connectionString = NextValue();
                    break;
                case "-r" or "--rabbitmq-connection-string":
                    rabbitMqConnectionString = NextValue();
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

        if (RequiresSqlServer(transport) && string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ArgumentException(
                $"The {transport} transport needs a SQL Server connection string: pass --connection-string or set {ConnectionStringEnvironmentVariable}.");
        }

        return new Options(transport, connectionString, rabbitMqConnectionString, message, TimeSpan.FromSeconds(durationSeconds), parallelism, backlog);
    }
}
