using NServiceBus.Transport;

namespace NServiceBusPerformanceTest;

public static class TransportConfiguration
{
    public static TransportDefinition Create(Options options)
    {
        TransportDefinition transport = options.Transport switch
        {
            TransportKind.SqlServer => new SqlServerTransport(options.ConnectionString!),
            // The learning transport caps message bodies at 64KB by default, which the large message exceeds.
            TransportKind.Learning => new LearningTransport { RestrictPayloadSize = false },
            _ => throw new ArgumentOutOfRangeException(nameof(options), options.Transport, "Unsupported transport"),
        };

        // Set explicitly so results don't depend on each transport's default (SQL Server defaults to
        // TransactionScope, which isn't supported on macOS/Linux).
        transport.TransportTransactionMode = TransportTransactionMode.SendsAtomicWithReceive;
        return transport;
    }
}
