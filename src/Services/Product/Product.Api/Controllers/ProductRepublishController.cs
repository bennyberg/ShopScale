using MassTransit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShopScale.ProductService.Data;
using ShopScale.ProductService.Domain;
using static Microsoft.Extensions.Hosting.JwtAuthenticationExtensions;

namespace ShopScale.ProductService.Controllers;

[ApiController]
[Route("products")]
[Authorize(Policy = AdminPolicy)]
public class ProductRepublishController(ProductDbContext db, IPublishEndpoint publisher) : ControllerBase
{
    private const int BatchSize = 200;

    /// <summary>
    /// POST /products/republish: republishes the current state of every product, deleted ones
    /// included (DESIGN.md §6.2, D46). Under /products so the gateway's existing route covers it.
    /// Used to fill a new or rebuilt projection, e.g. Order's price catalog. Safe to run any time:
    /// consumers ignore versions they already have.
    /// </summary>
    [HttpPost("republish")]
    public async Task<IActionResult> RepublishCatalog(CancellationToken ct)
    {
        var count = 0;
        var lastId = Guid.Empty;
        while (true)
        {
            // Keyset paging: small transactions, and no product is skipped or sent twice.
            var batch = await db.Products.AsNoTracking()
                .Where(p => p.Id.CompareTo(lastId) > 0)
                .OrderBy(p => p.Id)
                .Take(BatchSize)
                .ToListAsync(ct);
            if (batch.Count == 0)
                break;

            foreach (var product in batch)
                await publisher.Publish(ProductEvents.CurrentState(product), ct);
            await db.SaveChangesAsync(ct); // writes this batch's messages to the outbox

            count += batch.Count;
            lastId = batch[^1].Id;
        }

        return Accepted(new { republished = count });
    }
}
