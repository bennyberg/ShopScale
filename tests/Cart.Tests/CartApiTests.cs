using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.CartService.Contracts;
using StackExchange.Redis;

namespace ShopScale.Cart.Tests;

public class CartApiTests(CartApiFactory factory) : IClassFixture<CartApiFactory>
{
    // ---------- basics ----------

    [Fact]
    public async Task New_user_has_an_empty_cart()
    {
        var (client, _) = NewUser();

        var cart = await client.GetFromJsonAsync<CartResponse>("/cart");

        Assert.Empty(cart!.Items);
    }

    [Fact]
    public async Task Cart_requires_a_token()
    {
        var response = await factory.CreateClient().GetAsync("/cart");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Adding_the_same_product_twice_adds_the_quantities()
    {
        var (client, _) = NewUser();
        var product = Guid.NewGuid();

        await AddAsync(client, product, 1);
        var response = await AddAsync(client, product, 2);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cart = await response.Content.ReadFromJsonAsync<CartResponse>();
        Assert.Equal(new CartItemResponse(product, 3), Assert.Single(cart!.Items));
    }

    [Fact]
    public async Task Each_user_sees_only_their_own_cart()
    {
        var (alice, _) = NewUser();
        var (bob, _) = NewUser();
        await AddAsync(alice, Guid.NewGuid(), 1);

        var bobsCart = await bob.GetFromJsonAsync<CartResponse>("/cart");

        Assert.Empty(bobsCart!.Items);
    }

    [Fact]
    public async Task Patch_sets_the_exact_quantity()
    {
        var (client, _) = NewUser();
        var product = Guid.NewGuid();
        await AddAsync(client, product, 4);

        var response = await client.PatchAsJsonAsync($"/cart/items/{product}", new SetQuantityRequest(2));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cart = await response.Content.ReadFromJsonAsync<CartResponse>();
        Assert.Equal(2, Assert.Single(cart!.Items).Qty);
    }

    [Fact]
    public async Task Patch_for_a_product_not_in_the_cart_returns_404()
    {
        var (client, _) = NewUser();

        var response = await client.PatchAsJsonAsync($"/cart/items/{Guid.NewGuid()}", new SetQuantityRequest(1));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Remove_and_clear()
    {
        var (client, _) = NewUser();
        var keep = Guid.NewGuid();
        var remove = Guid.NewGuid();
        await AddAsync(client, keep, 1);
        await AddAsync(client, remove, 1);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/cart/items/{remove}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/cart/items/{remove}")).StatusCode); // idempotent
        Assert.Equal(keep, Assert.Single((await client.GetFromJsonAsync<CartResponse>("/cart"))!.Items).ProductId);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/cart")).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<CartResponse>("/cart"))!.Items);
    }

    [Fact]
    public async Task Cart_gets_a_sliding_expiry()
    {
        var (client, userId) = NewUser();
        await AddAsync(client, Guid.NewGuid(), 1);

        var redis = factory.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        var ttl = await redis.KeyTimeToLiveAsync($"cart:{userId}");

        Assert.NotNull(ttl);
        Assert.InRange(ttl.Value, TimeSpan.FromDays(29), TimeSpan.FromDays(30));
    }

    // ---------- validation and limits ----------

    [Fact]
    public async Task Invalid_requests_return_400()
    {
        var (client, _) = NewUser();

        Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(client, Guid.NewGuid(), 0)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/cart/items", new { qty = 1 })).StatusCode); // no productId
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PatchAsJsonAsync($"/cart/items/{Guid.NewGuid()}",
                new SetQuantityRequest(CartApiFactory.MaxQuantityPerLine + 1))).StatusCode);
    }

    [Fact]
    public async Task Quantity_per_line_is_limited()
    {
        var (client, _) = NewUser();
        var product = Guid.NewGuid();
        await AddAsync(client, product, CartApiFactory.MaxQuantityPerLine);

        var response = await AddAsync(client, product, 1);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(CartApiFactory.MaxQuantityPerLine,
            Assert.Single((await client.GetFromJsonAsync<CartResponse>("/cart"))!.Items).Qty);
    }

    [Fact]
    public async Task Number_of_lines_is_limited()
    {
        var (client, _) = NewUser();
        for (var i = 0; i < CartApiFactory.MaxLines; i++)
            await AddAsync(client, Guid.NewGuid(), 1);

        var response = await AddAsync(client, Guid.NewGuid(), 1);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Parallel_adds_never_exceed_the_line_limit()
    {
        var (client, _) = NewUser();

        // 10 requests at once for 10 different products: the Lua script makes
        // "check the limit, then write" atomic, so exactly MaxLines succeed.
        var responses = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => AddAsync(client, Guid.NewGuid(), 1)));

        Assert.Equal(CartApiFactory.MaxLines, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(CartApiFactory.MaxLines, (await client.GetFromJsonAsync<CartResponse>("/cart"))!.Items.Count);
    }

    // ---------- internal endpoint ----------

    [Fact]
    public async Task Internal_endpoint_requires_the_api_key()
    {
        var (client, userId) = NewUser();
        var product = Guid.NewGuid();
        await AddAsync(client, product, 2);
        var internalClient = factory.CreateClient();

        var noKey = await internalClient.GetAsync($"/internal/cart/{userId}");

        var wrongKey = new HttpRequestMessage(HttpMethod.Get, $"/internal/cart/{userId}");
        wrongKey.Headers.Add("X-Internal-Api-Key", "wrong");
        var wrongKeyResponse = await internalClient.SendAsync(wrongKey);

        var rightKey = new HttpRequestMessage(HttpMethod.Get, $"/internal/cart/{userId}");
        rightKey.Headers.Add("X-Internal-Api-Key", CartApiFactory.InternalApiKey);
        var rightKeyResponse = await internalClient.SendAsync(rightKey);

        Assert.Equal(HttpStatusCode.Unauthorized, noKey.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongKeyResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, rightKeyResponse.StatusCode);
        var cart = await rightKeyResponse.Content.ReadFromJsonAsync<CartResponse>();
        Assert.Equal(new CartItemResponse(product, 2), Assert.Single(cart!.Items));
    }

    [Fact]
    public async Task User_token_does_not_open_the_internal_endpoint()
    {
        var (client, userId) = NewUser();

        var response = await client.GetAsync($"/internal/cart/{userId}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Health_endpoints_report_healthy()
    {
        var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
    }

    // ---------- helpers ----------

    private (HttpClient Client, Guid UserId) NewUser()
    {
        var userId = Guid.NewGuid();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", factory.Jwt.CreateToken(userId, "customer"));
        return (client, userId);
    }

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, Guid productId, int qty) =>
        client.PostAsJsonAsync("/cart/items", new AddCartItemRequest(productId, qty));
}
