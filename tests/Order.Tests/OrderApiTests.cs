using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.OrderService.Checkout;
using ShopScale.OrderService.Contracts;
using ShopScale.OrderService.Data;
using ShopScale.OrderService.Domain;
using ShopScale.Testing;

namespace ShopScale.Order.Tests;

public class OrderApiTests(OrderApiFactory factory) : IClassFixture<OrderApiFactory>
{
    // ---------- checkout ----------

    [Fact]
    public async Task Checkout_creates_a_submitted_order_with_a_price_snapshot()
    {
        var (client, userId) = NewUser();
        var mug = factory.Prices.Add("Mug", 1250);
        var tea = factory.Prices.Add("Tea", 499);
        factory.Cart.Set(userId, new CartLine(mug, 2), new CartLine(tea, 1));

        var response = await CheckoutAsync(client);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        var accepted = await response.Content.ReadFromJsonAsync<CheckoutResponse>();
        Assert.Equal("Submitted", accepted!.Status);

        // Price changes after checkout don't change the order.
        factory.Prices.SetPrice(mug, 9999);

        var order = await client.GetFromJsonAsync<OrderResponse>($"/orders/{accepted.OrderId}");
        Assert.Equal(2 * 1250 + 499, order!.TotalCents);
        Assert.Equal("USD", order.Currency);
        var mugLine = Assert.Single(order.Lines, l => l.ProductId == mug);
        Assert.Equal(("Mug", 2, 1250L, 2500L), (mugLine.Name, mugLine.Qty, mugLine.UnitPriceCents, mugLine.LineTotalCents));
    }

    [Fact]
    public async Task Checkout_requires_an_idempotency_key()
    {
        var (client, _) = NewUser();

        var response = await client.PostAsync("/orders/checkout", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Same_idempotency_key_returns_the_same_order()
    {
        var (client, userId) = NewUserWithCart();
        var key = Guid.NewGuid().ToString();

        var first = await (await CheckoutAsync(client, key)).Content.ReadFromJsonAsync<CheckoutResponse>();
        var second = await CheckoutAsync(client, key);

        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        Assert.Equal(first!.OrderId, (await second.Content.ReadFromJsonAsync<CheckoutResponse>())!.OrderId);
        Assert.Equal(1, (await ListAsync(client)).TotalCount);
    }

    [Fact]
    public async Task Parallel_checkouts_with_the_same_key_create_one_order()
    {
        var (client, _) = NewUserWithCart();
        var key = Guid.NewGuid().ToString();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => CheckoutAsync(client, key)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Accepted, r.StatusCode));
        var ids = await Task.WhenAll(responses.Select(async r => (await r.Content.ReadFromJsonAsync<CheckoutResponse>())!.OrderId));
        Assert.Single(ids.Distinct());
        Assert.Equal(1, (await ListAsync(client)).TotalCount);
    }

    [Fact]
    public async Task Different_keys_create_different_orders()
    {
        var (client, _) = NewUserWithCart();

        await CheckoutAsync(client);
        await CheckoutAsync(client);

        Assert.Equal(2, (await ListAsync(client)).TotalCount);
    }

    [Fact]
    public async Task Empty_cart_returns_422()
    {
        var (client, _) = NewUser();

        var response = await CheckoutAsync(client);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_products_reject_the_whole_checkout()
    {
        var (client, userId) = NewUser();
        var known = factory.Prices.Add("Known", 100);
        var unknown = Guid.NewGuid();
        factory.Cart.Set(userId, new CartLine(known, 1), new CartLine(unknown, 1));

        var response = await CheckoutAsync(client);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var reported = body.RootElement.GetProperty("unavailableProductIds").EnumerateArray().Select(e => e.GetGuid());
        Assert.Equal([unknown], reported);
        Assert.Equal(0, (await ListAsync(client)).TotalCount);
    }

    [Fact]
    public async Task Mixed_currencies_return_422()
    {
        var (client, userId) = NewUser();
        factory.Cart.Set(userId,
            new CartLine(factory.Prices.Add("Dollars", 100, "USD"), 1),
            new CartLine(factory.Prices.Add("Shekels", 100, "ILS"), 1));

        var response = await CheckoutAsync(client);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Cart_service_down_returns_503()
    {
        var (client, _) = NewUserWithCart();
        factory.Cart.Unavailable = true;
        try
        {
            var response = await CheckoutAsync(client);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
        finally
        {
            factory.Cart.Unavailable = false;
        }
    }

    // ---------- reading orders ----------

    [Fact]
    public async Task List_shows_only_my_orders_newest_first()
    {
        var (me, _) = NewUserWithCart();
        var (other, _) = NewUserWithCart();
        var first = await CheckoutIdAsync(me);
        var second = await CheckoutIdAsync(me);
        await CheckoutIdAsync(other);

        var mine = await ListAsync(me);

        Assert.Equal([second, first], mine.Items.Select(o => o.Id));
    }

    [Fact]
    public async Task Other_users_orders_are_not_found_but_admins_can_see_them()
    {
        var (owner, _) = NewUserWithCart();
        var (stranger, _) = NewUser();
        var (admin, _) = NewUser("admin");
        var orderId = await CheckoutIdAsync(owner);

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/orders/{orderId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/orders/{orderId}")).StatusCode);
    }

    [Fact]
    public async Task Orders_require_a_token()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/orders")).StatusCode);
    }

    // ---------- status changes ----------

    [Fact]
    public async Task Customer_can_cancel_a_submitted_order_and_cancelling_twice_is_fine()
    {
        var (client, _) = NewUserWithCart();
        var orderId = await CheckoutIdAsync(client);

        var first = await client.PostAsync($"/orders/{orderId}/cancel", null);
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode); // the saga cancels it (D48)
        await factory.WaitForStatusAsync(orderId, OrderStatus.Cancelled);

        var second = await client.PostAsync($"/orders/{orderId}/cancel", null);
        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        var order = await second.Content.ReadFromJsonAsync<OrderResponse>();
        Assert.Equal(("Cancelled", "Cancelled by customer"), (order!.Status, order.CancelReason));
    }

    [Fact]
    public async Task Customer_cannot_cancel_a_shipped_order()
    {
        var (client, _) = NewUserWithCart();
        var orderId = await CheckoutIdAsync(client);
        await SetStatusInDatabaseAsync(orderId, OrderStatus.Shipped);

        var response = await client.PostAsync($"/orders/{orderId}/cancel", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Request_spans_carry_the_user_and_the_order()
    {
        using var spans = new SpanCapture("Microsoft.AspNetCore");
        var (customer, userId) = NewUserWithCart();

        var orderId = await CheckoutIdAsync(customer);
        await customer.GetAsync($"/orders/{orderId}");

        // Checkout tags its span once the order exists; GET /orders/{orderId} gets it from the route.
        var checkout = await spans.WithTagAsync("order.id", orderId.ToString(), s => s.GetTagItem("http.request.method") as string == "POST");
        var get = await spans.WithTagAsync("order.id", orderId.ToString(), s => s.GetTagItem("http.request.method") as string == "GET");
        Assert.Equal(userId.ToString(), checkout.GetTagItem("user.id"));
        Assert.Equal(userId.ToString(), get.GetTagItem("user.id"));
    }

    [Fact]
    public async Task Admin_ships_and_delivers_a_confirmed_order()
    {
        var (customer, _) = NewUserWithCart();
        var (admin, _) = NewUser("admin");
        var orderId = await CheckoutIdAsync(customer);
        await SetStatusInDatabaseAsync(orderId, OrderStatus.Confirmed); // Phase 2: the saga does this

        var shipped = await admin.PatchAsJsonAsync($"/orders/{orderId}/status", new { status = "Shipped" });
        var delivered = await admin.PatchAsJsonAsync($"/orders/{orderId}/status", new { status = "Delivered" });

        Assert.Equal(HttpStatusCode.OK, shipped.StatusCode);
        Assert.Equal("Delivered", (await delivered.Content.ReadFromJsonAsync<OrderResponse>())!.Status);
    }

    [Fact]
    public async Task Admin_cannot_ship_a_submitted_order()
    {
        var (customer, _) = NewUserWithCart();
        var (admin, _) = NewUser("admin");
        var orderId = await CheckoutIdAsync(customer);

        var response = await admin.PatchAsJsonAsync($"/orders/{orderId}/status", new { status = "Shipped" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Status_change_needs_an_admin_and_a_valid_target()
    {
        var (customer, _) = NewUserWithCart();
        var (admin, _) = NewUser("admin");
        var orderId = await CheckoutIdAsync(customer);

        var byCustomer = await customer.PatchAsJsonAsync($"/orders/{orderId}/status", new { status = "Shipped" });
        var invalidTarget = await admin.PatchAsJsonAsync($"/orders/{orderId}/status", new { status = "Confirmed" });

        Assert.Equal(HttpStatusCode.Forbidden, byCustomer.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalidTarget.StatusCode);
    }

    [Fact]
    public async Task Concurrent_status_changes_cannot_both_win()
    {
        var (customer, _) = NewUserWithCart();
        var orderId = await CheckoutIdAsync(customer);
        await SetStatusInDatabaseAsync(orderId, OrderStatus.AwaitingPayment);

        // Two requests read the same order version...
        await using var scopeA = factory.Services.CreateAsyncScope();
        await using var scopeB = factory.Services.CreateAsyncScope();
        var dbA = scopeA.ServiceProvider.GetRequiredService<OrderDbContext>();
        var dbB = scopeB.ServiceProvider.GetRequiredService<OrderDbContext>();
        var asSeenByA = await dbA.Orders.SingleAsync(o => o.Id == orderId);
        var asSeenByB = await dbB.Orders.SingleAsync(o => o.Id == orderId);

        // ...A cancels and saves first; B's save is based on a stale version and is rejected (xmin).
        Assert.True(asSeenByA.TryCancel("customer", DateTimeOffset.UtcNow));
        await dbA.SaveChangesAsync();
        asSeenByB.ForceStatus(OrderStatus.Confirmed);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => dbB.SaveChangesAsync());
    }

    [Fact]
    public async Task Health_endpoints_report_healthy()
    {
        var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
    }

    // ---------- helpers ----------

    private (HttpClient Client, Guid UserId) NewUser(params string[] extraRoles)
    {
        var userId = Guid.NewGuid();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", factory.Jwt.CreateToken(userId, ["customer", .. extraRoles]));
        return (client, userId);
    }

    private (HttpClient Client, Guid UserId) NewUserWithCart()
    {
        var (client, userId) = NewUser();
        factory.Cart.Set(userId, new CartLine(factory.Prices.Add("Widget", 1000), 1));
        return (client, userId);
    }

    private static Task<HttpResponseMessage> CheckoutAsync(HttpClient client, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/orders/checkout");
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return client.SendAsync(request);
    }

    private static async Task<Guid> CheckoutIdAsync(HttpClient client)
    {
        var response = await CheckoutAsync(client);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CheckoutResponse>())!.OrderId;
    }

    private static async Task<PagedResponse<OrderResponse>> ListAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<PagedResponse<OrderResponse>>("/orders?pageSize=50"))!;

    /// <summary>Puts an order into a state Phase 1 can't reach through the API (the saga does it in Phase 2).</summary>
    private async Task SetStatusInDatabaseAsync(Guid orderId, OrderStatus status)
    {
        // Checkout also starts the saga, which moves the order to ReservingStock in the background
        // (the fakes never reply, so that's its only write). Wait for it first: writing at the same
        // time fails the xmin check (DbUpdateConcurrencyException) or is overwritten.
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
            var order = await db.Orders.SingleAsync(o => o.Id == orderId);
            if (order.Status != OrderStatus.Submitted)
            {
                order.ForceStatus(status);
                await db.SaveChangesAsync();
                return;
            }
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"The saga didn't pick up order {orderId}.");
            await Task.Delay(25);
        }
    }
}
