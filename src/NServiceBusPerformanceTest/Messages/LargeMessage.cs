namespace NServiceBusPerformanceTest;

// LargeMessage -> CatalogSection -> CatalogItem -> ItemAttribute
public sealed class LargeMessage : ICommand
{
    public Guid CatalogId { get; set; }
    public string Name { get; set; } = "";
    public DateTimeOffset GeneratedAt { get; set; }
    public List<CatalogSection> Sections { get; set; } = [];
}

public sealed class CatalogSection
{
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public List<CatalogItem> Items { get; set; } = [];
}

public sealed class CatalogItem
{
    public string Sku { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Price { get; set; }
    public int StockLevel { get; set; }
    public List<ItemAttribute> Attributes { get; set; } = [];
    public List<string> ImageUrls { get; set; } = [];
}

public sealed class ItemAttribute
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
}
