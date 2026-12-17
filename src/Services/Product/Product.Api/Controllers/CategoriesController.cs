using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ShopScale.ProductService.Contracts;
using ShopScale.ProductService.Data;
using ShopScale.ProductService.Domain;
using static Microsoft.Extensions.Hosting.JwtAuthenticationExtensions;

namespace ShopScale.ProductService.Controllers;

[ApiController]
[Route("categories")]
public class CategoriesController(ProductDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<CategoryResponse>> List(CancellationToken ct) =>
        await db.Categories.AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new CategoryResponse(c.Id, c.Name, c.Slug))
            .ToListAsync(ct);

    [HttpPost]
    [Authorize(Policy = AdminPolicy)]
    public async Task<IActionResult> Create(CreateCategoryRequest request, CancellationToken ct)
    {
        var category = new Category { Id = Guid.NewGuid(), Name = request.Name, Slug = request.Slug };
        db.Categories.Add(category);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // The unique index on Slug is the source of truth, even if two requests race.
            return Problem(statusCode: StatusCodes.Status409Conflict, title: $"Category slug '{request.Slug}' already exists.");
        }

        return Created("/categories", new CategoryResponse(category.Id, category.Name, category.Slug));
    }

    /// <summary>Deletes the category. Products stay; only their link to this category is removed.</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Policy = AdminPolicy)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        // ExecuteDelete runs one DELETE statement; the join table rows go with it (ON DELETE CASCADE).
        var deleted = await db.Categories.Where(c => c.Id == id).ExecuteDeleteAsync(ct);
        return deleted == 0
            ? Problem(statusCode: StatusCodes.Status404NotFound, title: "Category not found.")
            : NoContent();
    }
}
