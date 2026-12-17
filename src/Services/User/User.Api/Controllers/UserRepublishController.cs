using MassTransit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShopScale.User.Api.Data;
using ShopScale.User.Api.Domain;

namespace ShopScale.User.Api.Controllers;

[ApiController]
[Route("users")]
[Authorize(Roles = Roles.Admin)]
public class UserRepublishController(UserDbContext db, IPublishEndpoint publisher) : ControllerBase
{
    private const int BatchSize = 200;

    /// <summary>
    /// POST /users/republish: publishes UserContactChanged with the current contact details of
    /// every user (D57, same idea as Product's D46). Fills a new or rebuilt projection, e.g.
    /// Notification's contacts, including users who registered before User published events.
    /// Safe to run any time: consumers ignore versions they already have.
    /// </summary>
    [HttpPost("republish")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Republish(CancellationToken ct)
    {
        var count = 0;
        var lastId = Guid.Empty;
        while (true)
        {
            // Keyset paging: small transactions, and no user is skipped or sent twice.
            var batch = await db.Users.AsNoTracking()
                .Where(u => u.Id.CompareTo(lastId) > 0)
                .OrderBy(u => u.Id)
                .Take(BatchSize)
                .ToListAsync(ct);
            if (batch.Count == 0)
                break;

            foreach (var user in batch)
                await publisher.Publish(UserEvents.ContactChanged(user), ct);
            await db.SaveChangesAsync(ct); // writes this batch's messages to the outbox

            count += batch.Count;
            lastId = batch[^1].Id;
        }

        return Accepted(new { republished = count });
    }
}
