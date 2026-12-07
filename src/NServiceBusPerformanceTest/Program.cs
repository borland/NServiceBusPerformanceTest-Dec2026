using System.Diagnostics;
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

MessageKind[] kinds = options.Message == MessageKind.All
    ? [MessageKind.Small, MessageKind.Medium, MessageKind.Large]
    : [options.Message];
var total = kinds.Length * options.Count;

foreach (var kind in kinds)
{
    var sample = MessageFactory.Create(kind, 0);
    var size = JsonSerializer.SerializeToUtf8Bytes(sample, sample.GetType()).Length;
    Console.WriteLine($"{kind} message: ~{size:N0} bytes as JSON");
}

var tracker = new ReceiveTracker(total);

var endpointConfiguration = new EndpointConfiguration("NServiceBusPerformanceTest");
endpointConfiguration.UseSerialization<SystemJsonSerializer>();
endpointConfiguration.UseTransport(TransportConfiguration.Create(options));
endpointConfiguration.EnableInstallers();

// args are deliberately not passed to the host builder: they're handled by Options, not host configuration.
var builder = Host.CreateApplicationBuilder();
builder.Services.AddSingleton(tracker);
builder.Services.AddNServiceBusEndpoint(endpointConfiguration);
using var host = builder.Build();

if (options.Transport == TransportKind.SqlServer)
{
    await SqlServerDatabase.EnsureExists(options.ConnectionString!);
}

Console.WriteLine($"Starting endpoint using the {options.Transport} transport");
await host.StartAsync();
try
{
    var messageSession = host.Services.GetRequiredService<IMessageSession>();

    var stopwatch = Stopwatch.StartNew();
    for (var i = 0; i < options.Count; i++)
    {
        foreach (var kind in kinds)
        {
            await messageSession.SendLocal(MessageFactory.Create(kind, i));
        }
    }
    Console.WriteLine($"Sent {total:N0} message(s) in {stopwatch.Elapsed}");

    try
    {
        await tracker.AllReceived.WaitAsync(options.Timeout);
    }
    catch (TimeoutException)
    {
        Console.Error.WriteLine($"Timed out after {options.Timeout}: received {tracker.Received:N0} of {total:N0} message(s)");
        return 2;
    }

    Console.WriteLine($"Received all {total:N0} message(s) in {stopwatch.Elapsed}");
    return 0;
}
finally
{
    await host.StopAsync();
}
