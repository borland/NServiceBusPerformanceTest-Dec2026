using System.Text;

namespace NServiceBusPerformanceTest;

// Builds deterministic sample messages; the same seed always produces the same content.
public static class MessageFactory
{
    static readonly string[] Words =
    [
        "alpha", "bravo", "charlie", "delta", "echo", "foxtrot", "golf", "hotel", "india", "juliet",
        "kilo", "lima", "mike", "november", "oscar", "papa", "quebec", "romeo", "sierra", "tango",
        "uniform", "victor", "whiskey", "xray", "yankee", "zulu", "widget", "sprocket", "gadget", "gizmo",
    ];

    public static object Create(MessageKind kind, int seed) => kind switch
    {
        MessageKind.Small => CreateSmall(seed),
        MessageKind.Medium => CreateMedium(seed),
        MessageKind.Large => CreateLarge(seed),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Cannot create a message for this kind"),
    };

    public static SmallMessage CreateSmall(int seed)
    {
        var random = new Random(seed);
        return new SmallMessage
        {
            Id = NewGuid(random),
            Name = Text(random, 20),
            Quantity = random.Next(1, 100),
            Price = Money(random),
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    public static MediumMessage CreateMedium(int seed)
    {
        var random = new Random(seed);
        return new MediumMessage
        {
            OrderId = NewGuid(random),
            OrderNumber = $"ORD-{random.Next(100000, 999999)}",
            PlacedAt = DateTimeOffset.UtcNow,
            Customer = new Customer
            {
                CustomerId = NewGuid(random),
                Name = Text(random, 20),
                Email = $"customer{random.Next(1000, 9999)}@example.com",
                ShippingAddress = CreateAddress(random),
                BillingAddress = CreateAddress(random),
            },
            Lines = Enumerable.Range(1, 12).Select(lineNumber => new OrderLine
            {
                LineNumber = lineNumber,
                Sku = $"SKU-{random.Next(10000, 99999)}",
                Description = Text(random, 60),
                Quantity = random.Next(1, 20),
                UnitPrice = Money(random),
                Product = new ProductInfo
                {
                    Category = Text(random, 12),
                    Manufacturer = Text(random, 16),
                    WeightKg = Math.Round(random.NextDouble() * 25, 2),
                    Tags = Enumerable.Range(0, 3).Select(_ => Text(random, 8)).ToList(),
                },
            }).ToList(),
        };
    }

    public static LargeMessage CreateLarge(int seed)
    {
        var random = new Random(seed);
        return new LargeMessage
        {
            CatalogId = NewGuid(random),
            Name = Text(random, 30),
            GeneratedAt = DateTimeOffset.UtcNow,
            Sections = Enumerable.Range(1, 10).Select(sectionNumber => new CatalogSection
            {
                Title = $"Section {sectionNumber}: {Text(random, 20)}",
                Description = Text(random, 300),
                Items = Enumerable.Range(1, 12).Select(_ => new CatalogItem
                {
                    Sku = $"SKU-{random.Next(10000, 99999)}",
                    Name = Text(random, 30),
                    Description = Text(random, 200),
                    Price = Money(random),
                    StockLevel = random.Next(0, 1000),
                    Attributes = Enumerable.Range(0, 5).Select(_ => new ItemAttribute
                    {
                        Name = Text(random, 10),
                        Value = Text(random, 20),
                    }).ToList(),
                    ImageUrls = Enumerable.Range(0, 2)
                        .Select(_ => $"https://images.example.com/catalog/{NewGuid(random)}.jpg")
                        .ToList(),
                }).ToList(),
            }).ToList(),
        };
    }

    static Address CreateAddress(Random random) => new()
    {
        Street = $"{random.Next(1, 999)} {Text(random, 15)} Street",
        City = Text(random, 12),
        Region = Text(random, 10),
        PostalCode = random.Next(1000, 99999).ToString(),
        Country = Text(random, 10),
    };

    static Guid NewGuid(Random random)
    {
        var bytes = new byte[16];
        random.NextBytes(bytes);
        return new Guid(bytes);
    }

    static decimal Money(Random random) => Math.Round((decimal)(random.NextDouble() * 500), 2);

    // Space-separated words, roughly `length` characters long.
    static string Text(Random random, int length)
    {
        var builder = new StringBuilder(length + 16);
        while (builder.Length < length)
        {
            if (builder.Length > 0)
            {
                builder.Append(' ');
            }
            builder.Append(Words[random.Next(Words.Length)]);
        }
        return builder.ToString();
    }
}
