using System.Linq.Expressions;
using ShopScale.ProductService.Contracts;

namespace ShopScale.ProductService.Domain;

public static class ProductMapping
{
    /// <summary>
    /// Product -> ProductResponse as an expression tree, so EF Core can translate it to SQL
    /// (only the needed columns are selected). The same mapping is compiled for in-memory use.
    /// </summary>
    public static readonly Expression<Func<Product, ProductResponse>> ToResponseExpression = p =>
        new ProductResponse(
            p.Id,
            p.Name,
            p.Description,
            p.PriceCents,
            p.Currency,
            p.Categories
                .OrderBy(c => c.Name)
                .Select(c => new CategoryResponse(c.Id, c.Name, c.Slug))
                .ToList(),
            p.Inventory != null ? p.Inventory.Available : 0);

    private static readonly Func<Product, ProductResponse> Compiled = ToResponseExpression.Compile();

    public static ProductResponse ToResponse(this Product product) => Compiled(product);
}
