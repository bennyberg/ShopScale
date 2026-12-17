namespace ShopScale.ProductService.Domain;

public class Category
{
    public Guid Id { get; set; }
    public required string Name { get; set; }

    /// <summary>URL-friendly unique key used in filters: GET /products?category=phones.</summary>
    public required string Slug { get; set; }

    public List<Product> Products { get; set; } = [];
}
