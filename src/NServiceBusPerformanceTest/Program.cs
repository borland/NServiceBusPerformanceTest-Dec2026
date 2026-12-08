using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NServiceBusPerformanceTest;

if (args is ["--help"] or ["-h"])
{
    Console.WriteLine(Options.Usage);
    return 0;
}

Options options;
try
{
    options = Options.Parse(args);
}
catch (Exception ex) when (ex is ArgumentException or FormatException)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine();
    Console.Error.WriteLine(Options.Usage);
    return 1;
}

var benchmark = new Benchmark(options.Message, options.Parallelism, options.Backlog, options.Duration);
var messageSize = JsonSerializer.SerializeToUtf8Bytes(benchmark.Message, benchmark.Message.GetType()).Length;

var endpointConfiguration = new EndpointConfiguration("NServiceBusPerformanceTest");
endpointConfiguration.UseSerialization<SystemJsonSerializer>();
var idempotency = TransportConfiguration.Apply(endpointConfiguration, options);
endpointConfiguration.EnableInstallers();
endpointConfiguration.LimitMessageProcessingConcurrencyTo(options.Parallelism);

// args are deliberately not passed to the host builder: they're handled by Options, not host configuration.
var builder = Host.CreateApplicationBuilder();
builder.Services.AddSingleton(benchmark);
builder.Services.AddNServiceBusEndpoint(endpointConfiguration);
using var host = builder.Build();

if (options.NeedsSqlServer)
{
    await SqlServerDatabase.EnsureExists(options.ConnectionString!);
    var truncated = await SqlServerDatabase.TruncateAllTables(options.ConnectionString!);
    Console.WriteLine($"Emptied {truncated} table(s) in the SQL Server database");
}

if (idempotency is not null)
{
    await IdempotencyBehavior.EnsureTableExists(options.ConnectionString!);
}

await host.StartAsync();
try
{
    Console.WriteLine(
        $"Running {options.Message} messages (~{messageSize:N0} bytes as JSON) on the {options.Transport} transport " +
        $"with parallelism {options.Parallelism} and backlog {options.Backlog} for {options.Duration.TotalSeconds:N0}s");

    await benchmark.Start(host.Services.GetRequiredService<IMessageSession>());
    await Task.Delay(options.Duration);

    try
    {
        await benchmark.Drained.WaitAsync(TimeSpan.FromSeconds(30));
    }
    catch (TimeoutException)
    {
        Console.Error.WriteLine("Warning: in-flight messages did not finish within 30s of the run ending.");
    }

    var processed = benchmark.Processed;
    Console.WriteLine();
    Console.WriteLine($"Messages processed: {processed:N0}");
    Console.WriteLine($"Duration:           {options.Duration.TotalSeconds:N0}s");
    Console.WriteLine($"Messages/second:    {processed / options.Duration.TotalSeconds:N1}");
    if (idempotency is not null)
    {
        Console.WriteLine($"Duplicates skipped: {idempotency.DuplicatesSkipped:N0}");
    }

    if (benchmark.StaleDropped > 0)
    {
        Console.WriteLine($"Dropped {benchmark.StaleDropped:N0} message(s) left over from earlier runs");
    }

    return 0;
}
finally
{
    await host.StopAsync();
}
