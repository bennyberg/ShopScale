using MassTransit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShopScale.Contracts.Products;
using ShopScale.ProductService.Contracts;
using ShopScale.ProductService.Data;
using ShopScale.ProductService.Domain;
using static Microsoft.Extensions.Hosting.JwtAuthenticationExtensions;

namespace ShopScale.ProductService.Controllers;

[ApiController]
[Route("products")]
public class ProductsController(ProductDbContext db, TimeProvider clock, IPublishEndpoint publisher) : ControllerBase
{
    // ---------- Public catalog ----------

    [HttpGet]
    public async Task<PagedResponse<ProductResponse>> List([FromQuery] ProductQuery query, CancellationToken ct)
    {
        var products = db.Products.AsNoTracking().Where(p => !p.IsDeleted);

        if (query.ParsedIds.Count > 0)
            products = products.Where(p => query.ParsedIds.Contains(p.Id)); // SQL: "Id" = ANY(@ids)

        if (!string.IsNullOrWhiteSpace(query.Category))
            products = products.Where(p => p.Categories.Any(c => c.Slug == query.Category));

        if (!string.IsNullOrWhiteSpace(query.Search))
            // ILIKE = case-insensitive LIKE in Postgres (DESIGN.md D26).
            // The explicit escape character matters: without it EF emits ESCAPE '' and "\%" would not work.
            products = products.Where(p => EF.Functions.ILike(p.Name, $"%{EscapeLike(query.Search.Trim())}%", @"\"));

        var total = await products.CountAsync(ct);
        var items = await products
            .OrderBy(p => p.Name).ThenBy(p => p.Id) // stable order, so pages don't overlap
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(ProductMapping.ToResponseExpression)
            .ToListAsync(ct);

        return new PagedResponse<ProductResponse>(items, query.Page, query.PageSize, total);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var product = await db.Products.AsNoTracking()
            .Where(p => p.Id == id && !p.IsDeleted)
            .Select(ProductMapping.ToResponseExpression)
            .SingleOrDefaultAsync(ct);

        return product is null ? NotFoundProblem() : Ok(product);
    }

    // ---------- Admin ----------

    [HttpPost]
    [Authorize(Policy = AdminPolicy)]
    public async Task<IActionResult> Create(CreateProductRequest request, CancellationToken ct)
    {
        var categories = await LoadCategoriesAsync(request.CategoryIds, ct);
        if (categories is null)
            return ValidationProblem(ModelState);

        var now = clock.GetUtcNow();
        var product = new Product
        {
            Id = Guid.NewGuid(),
            Name = request.Name,
            Description = request.Description ?? "",
            PriceCents = request.PriceCents,
            Currency = request.Currency,
            Categories = categories,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
            Inventory = new Inventory { Available = request.InitialStock },
        };

        db.Products.Add(product);
        // Goes into the outbox table and is saved with the product in one transaction (D44).
        await publisher.Publish(ProductEvents.Created(product), ct);
        await db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(Get), new { id = product.Id }, product.ToResponse());
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = AdminPolicy)]
    public async Task<IActionResult> Update(Guid id, UpdateProductRequest request, CancellationToken ct)
    {
        var product = await db.Products
            .Include(p => p.Categories)
            .Include(p => p.Inventory)
            .SingleOrDefaultAsync(p => p.Id == id && !p.IsDeleted, ct);
        if (product is null)
            return NotFoundProblem();

        var categories = await LoadCategoriesAsync(request.CategoryIds, ct);
        if (categories is null)
            return ValidationProblem(ModelState);

        product.Name = request.Name;
        product.Description = request.Description ?? "";
        product.PriceCents = request.PriceCents;
        product.Currency = request.Currency;
        product.Categories.Clear();
        product.Categories.AddRange(categories);
        product.Version++;
        product.UpdatedAt = clock.GetUtcNow();

        await publisher.Publish(ProductEvents.Updated(product), ct);
        await db.SaveChangesAsync(ct);
        return Ok(product.ToResponse());
    }

    /// <summary>Soft delete (D24). Deleting an already deleted product is a no-op (idempotent).</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Policy = AdminPolicy)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var product = await db.Products.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (product is null)
            return NotFoundProblem();

        if (!product.IsDeleted)
        {
            product.IsDeleted = true;
            product.Version++;
            product.UpdatedAt = clock.GetUtcNow();
            await publisher.Publish(new ProductDeleted(product.Id, product.Version), ct);
            await db.SaveChangesAsync(ct);
        }

        return NoContent();
    }

    /// <summary>Sets the number of units available for sale (D27). Reserved units are not touched.</summary>
    [HttpPut("{id:guid}/stock")]
    [Authorize(Policy = AdminPolicy)]
    public async Task<IActionResult> SetStock(Guid id, SetStockRequest request, CancellationToken ct)
    {
        var product = await db.Products
            .Include(p => p.Inventory)
            .SingleOrDefaultAsync(p => p.Id == id && !p.IsDeleted, ct);
        if (product is null)
            return NotFoundProblem();

        product.Inventory ??= new Inventory { ProductId = product.Id };
        product.Inventory.Available = request.Available;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone else changed this product's stock between our read and write.
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Stock was changed concurrently. Retry the request.");
        }

        return Ok(new StockResponse(product.Id, product.Inventory.Available, product.Inventory.Reserved));
    }

    // ---------- helpers ----------

    /// <summary>Loads the requested categories, or adds a validation error and returns null if any id is unknown.</summary>
    private async Task<List<Category>?> LoadCategoriesAsync(IReadOnlyList<Guid>? ids, CancellationToken ct)
    {
        var distinct = (ids ?? []).Distinct().ToList();
        var categories = await db.Categories.Where(c => distinct.Contains(c.Id)).ToListAsync(ct);

        var missing = distinct.Except(categories.Select(c => c.Id)).ToList();
        if (missing.Count == 0)
            return categories;

        ModelState.AddModelError("CategoryIds", $"Unknown category id(s): {string.Join(", ", missing)}");
        return null;
    }

    /// <summary>Escapes LIKE wildcards so a search for "50%" matches the text "50%".</summary>
    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    private ObjectResult NotFoundProblem() =>
        Problem(statusCode: StatusCodes.Status404NotFound, title: "Product not found.");
}
