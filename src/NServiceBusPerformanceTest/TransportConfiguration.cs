using Microsoft.Data.SqlClient;
using NServiceBus.Transport;

namespace NServiceBusPerformanceTest;

public static class TransportConfiguration
{
    // Returns the idempotency behavior when the mode uses one (RabbitWithManualIdempotency only), so the caller can create
    // its table and report on it.
    public static IdempotencyBehavior? Apply(EndpointConfiguration endpointConfiguration, Options options)
    {
        TransportDefinition transport = options.Transport switch
        {
            TransportKind.SqlAtomic => new SqlServerTransport(options.ConnectionString!)
            {
                // Matches Octopus Server (EndpointConfigurationExtensionMethods.ConfigureQueuePeeker): the default
                // 1s delay before re-polling an empty queue leaves the endpoint idle between sequential messages.
                QueuePeeker = { Delay = TimeSpan.FromMilliseconds(100) },
                // Set explicitly so results don't depend on the transport's default (TransactionScope, which isn't
                // supported on macOS/Linux).
                TransportTransactionMode = TransportTransactionMode.SendsAtomicWithReceive,
            },
            TransportKind.RabbitOutbox or TransportKind.RabbitWithManualIdempotency or TransportKind.RabbitWithoutIdempotency => new RabbitMQTransport(
                RoutingTopology.Conventional(QueueType.Quorum),
                options.RabbitMqConnectionString)
            {
                // ReceiveOnly is the highest mode RabbitMQ supports. RabbitOutbox gets exactly-once processing from
                // the outbox; RabbitWithManualIdempotency gets it from IdempotencyBehavior. RabbitWithoutIdempotency has no
                // exactly-once protection at all: it is the baseline cost of RabbitMQ alone.
                TransportTransactionMode = TransportTransactionMode.ReceiveOnly,
            },
            // The learning transport caps message bodies at 64KB by default, which the large message exceeds.
            TransportKind.Learning => new LearningTransport
            {
                RestrictPayloadSize = false,
                TransportTransactionMode = TransportTransactionMode.SendsAtomicWithReceive,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(options), options.Transport, "Unsupported transport"),
        };

        endpointConfiguration.UseTransport(transport);

        if (options.Transport == TransportKind.RabbitOutbox)
        {
            // Same persistence package and dialect as Octopus Server (ConfigureSqlPersistence). The installers create
            // the outbox table.
            var persistence = endpointConfiguration.UsePersistence<SqlPersistence>();
            persistence.SqlDialect<SqlDialect.MsSqlServer>();
            persistence.ConnectionBuilder(() => new SqlConnection(options.ConnectionString));
            endpointConfiguration.EnableOutbox();
        }

        if (options.Transport == TransportKind.RabbitWithManualIdempotency)
        {
            var idempotency = new IdempotencyBehavior(options.ConnectionString!);
            endpointConfiguration.Pipeline.Register(
                idempotency,
                "Skips messages whose ID is already recorded in " + IdempotencyBehavior.TableName);
            return idempotency;
        }

        return null;
    }
}
