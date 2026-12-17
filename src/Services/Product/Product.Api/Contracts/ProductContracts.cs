using System.ComponentModel.DataAnnotations;

namespace ShopScale.ProductService.Contracts;

// HTTP DTOs for this service only. [ApiController] validates the attributes and answers 400 on failure.

public record CategoryResponse(Guid Id, string Name, string Slug);

/// <summary>A product as buyers see it. Available = units that can still be ordered.</summary>
public record ProductResponse(
    Guid Id,
    string Name,
    string Description,
    long PriceCents,
    string Currency,
    IReadOnlyList<CategoryResponse> Categories,
    int Available);

public record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

/// <summary>Query string of GET /products. All parameters are optional.</summary>
public class ProductQuery : IValidatableObject
{
    public const int MaxIds = 100;

    /// <summary>
    /// Comma-separated product ids, e.g. "?ids=a,b,c" (D30). Lets the frontend fetch names and
    /// prices for everything in the cart with one call. Unknown or deleted ids are simply absent.
    /// </summary>
    [MaxLength(MaxIds * 37)] public string? Ids { get; set; }

    /// <summary>The parsed <see cref="Ids"/>; empty when the parameter is not used. Filled by Validate.</summary>
    public IReadOnlyList<Guid> ParsedIds { get; private set; } = [];

    /// <summary>Category slug, e.g. "books".</summary>
    [MaxLength(100)] public string? Category { get; set; }

    /// <summary>Case-insensitive substring of the product name.</summary>
    [MaxLength(100)] public string? Search { get; set; }

    [Range(1, 10_000)] public int Page { get; set; } = 1;
    [Range(1, 100)] public int PageSize { get; set; } = 20;

    /// <summary>[ApiController] calls this after the attribute checks; errors become a 400 response.</summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Ids))
            yield break;

        var parts = Ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var parsed = new List<Guid>();
        foreach (var part in parts)
        {
            if (!Guid.TryParse(part, out var id))
            {
                yield return new ValidationResult($"'{part}' is not a valid product id.", [nameof(Ids)]);
                yield break;
            }
            parsed.Add(id);
        }

        if (parsed.Count > MaxIds)
            yield return new ValidationResult($"At most {MaxIds} ids per request.", [nameof(Ids)]);

        ParsedIds = parsed.Distinct().ToList();
    }
}

public record CreateProductRequest(
    [Required, MaxLength(200)] string Name,
    [MaxLength(4000)] string? Description,
    [Range(0, long.MaxValue)] long PriceCents,
    [Required, RegularExpression("^[A-Z]{3}$", ErrorMessage = "Currency must be a 3-letter ISO 4217 code, e.g. USD.")] string Currency,
    IReadOnlyList<Guid>? CategoryIds,
    [Range(0, int.MaxValue)] int InitialStock = 0);

public record UpdateProductRequest(
    [Required, MaxLength(200)] string Name,
    [MaxLength(4000)] string? Description,
    [Range(0, long.MaxValue)] long PriceCents,
    [Required, RegularExpression("^[A-Z]{3}$", ErrorMessage = "Currency must be a 3-letter ISO 4217 code, e.g. USD.")] string Currency,
    IReadOnlyList<Guid>? CategoryIds);

public record SetStockRequest([Range(0, int.MaxValue)] int Available);

public record StockResponse(Guid ProductId, int Available, int Reserved);

public record CreateCategoryRequest(
    [Required, MaxLength(100)] string Name,
    [Required, MaxLength(100), RegularExpression("^[a-z0-9]+(-[a-z0-9]+)*$",
        ErrorMessage = "Slug must be lowercase letters, digits and single dashes, e.g. home-kitchen.")] string Slug);
