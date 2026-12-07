namespace NServiceBusPerformanceTest;

// Two levels of nesting: MediumMessage -> Customer -> Address, and MediumMessage -> OrderLine -> ProductInfo.
public sealed class MediumMessage : ICommand
{
    public Guid OrderId { get; set; }
    public string OrderNumber { get; set; } = "";
    public DateTimeOffset PlacedAt { get; set; }
    public Customer Customer { get; set; } = new();
    public List<OrderLine> Lines { get; set; } = [];
}

public sealed class Customer
{
    public Guid CustomerId { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public Address ShippingAddress { get; set; } = new();
    public Address BillingAddress { get; set; } = new();
}

public sealed class Address
{
    public string Street { get; set; } = "";
    public string City { get; set; } = "";
    public string Region { get; set; } = "";
    public string PostalCode { get; set; } = "";
    public string Country { get; set; } = "";
}

public sealed class OrderLine
{
    public int LineNumber { get; set; }
    public string Sku { get; set; } = "";
    public string Description { get; set; } = "";
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public ProductInfo Product { get; set; } = new();
}

public sealed class ProductInfo
{
    public string Category { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public double WeightKg { get; set; }
    public List<string> Tags { get; set; } = [];
}
