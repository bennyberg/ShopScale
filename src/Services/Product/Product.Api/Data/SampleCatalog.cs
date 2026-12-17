using ShopScale.ProductService.Domain;

namespace ShopScale.ProductService.Data;

/// <summary>Demo data for Development (D28). Some products belong to two categories.</summary>
public static class SampleCatalog
{
    public static List<Product> Create(DateTimeOffset now)
    {
        var electronics = new Category { Id = Guid.NewGuid(), Name = "Electronics", Slug = "electronics" };
        var books = new Category { Id = Guid.NewGuid(), Name = "Books", Slug = "books" };
        var home = new Category { Id = Guid.NewGuid(), Name = "Home & Kitchen", Slug = "home-kitchen" };
        var sports = new Category { Id = Guid.NewGuid(), Name = "Sports & Outdoors", Slug = "sports" };

        Product P(string name, long priceCents, int stock, string description, params Category[] categories) => new()
        {
            Id = Guid.NewGuid(),
            Name = name,
            Description = description,
            PriceCents = priceCents,
            Currency = "USD",
            Categories = [.. categories],
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
            Inventory = new Inventory { Available = stock },
        };

        return
        [
            P("Wireless Earbuds", 7999, 120, "Bluetooth earbuds with a charging case.", electronics),
            P("Mechanical Keyboard", 12900, 40, "Tenkeyless keyboard with hot-swappable switches.", electronics),
            P("27-inch Monitor", 28900, 15, "1440p IPS monitor, 144 Hz.", electronics),
            P("USB-C Hub", 3499, 200, "7-in-1 hub: HDMI, USB-A, SD card, Ethernet.", electronics),
            P("Smart Watch", 19900, 0, "Fitness tracking, GPS and heart-rate monitor.", electronics, sports),
            P("Clean Code", 3999, 60, "A handbook of agile software craftsmanship.", books),
            P("Designing Data-Intensive Applications", 4999, 35, "Reliable, scalable and maintainable systems.", books),
            P("The Pragmatic Programmer", 4499, 50, "Your journey to mastery, 20th anniversary edition.", books),
            P("Microservices Patterns", 4799, 25, "With examples in Java.", books),
            P("The Mediterranean Cookbook", 2999, 30, "Simple recipes from the Mediterranean coast.", books, home),
            P("Chef's Knife", 8900, 45, "20 cm stainless steel chef's knife.", home),
            P("Cast Iron Skillet", 3999, 70, "Pre-seasoned 26 cm skillet.", home),
            P("Espresso Machine", 34900, 10, "15-bar pump espresso machine with milk frother.", home, electronics),
            P("French Press", 2499, 90, "1 liter borosilicate glass French press.", home),
            P("Bamboo Cutting Board", 1999, 150, "Large board with juice groove.", home),
            P("Yoga Mat", 2999, 80, "6 mm non-slip mat.", sports),
            P("Adjustable Dumbbells", 21900, 12, "Pair, 2.5 to 24 kg each.", sports),
            P("Running Shoes", 11900, 55, "Lightweight daily trainers.", sports),
            P("Insulated Water Bottle", 2799, 140, "750 ml, keeps drinks cold for 24 hours.", sports, home),
            P("Camping Tent", 15900, 8, "Two-person, three-season tent.", sports),
        ];
    }
}
