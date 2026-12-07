namespace NServiceBusPerformanceTest;

public sealed class SmallMessage : ICommand
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public int Quantity { get; set; }
    public decimal Price { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
