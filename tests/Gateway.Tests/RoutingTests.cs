using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace ShopScale.Gateway.Tests;

public class RoutingTests(GatewayFactory factory) : IClassFixture<GatewayFactory>
{
    // ---------- routing ----------

    [Theory]
    [InlineData("POST", "/api/auth/login", "user", "/auth/login")]
    [InlineData("GET", "/api/users/me", "user", "/users/me")]
    [InlineData("GET", "/api/products", "product", "/products")]
    [InlineData("GET", "/api/products/abc", "product", "/products/abc")]
    [InlineData("GET", "/api/categories", "product", "/categories")]
    [InlineData("POST", "/api/cart/items", "cart", "/cart/items")]
    [InlineData("POST", "/api/orders/checkout", "order", "/orders/checkout")]
    [InlineData("GET", "/api/orders/abc", "order", "/orders/abc")]
    [InlineData("GET", "/api/payments/order/abc", "payment", "/payments/order/abc")]
    public async Task Routes_strip_api_and_reach_the_right_service(string method, string path, string service, string backendPath)
    {
        var response = await SendAsync(method, path, token: factory.Jwt.CreateToken("customer"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var echo = await response.Content.ReadFromJsonAsync<EchoResponse>();
        Assert.Equal((service, method, backendPath), (echo!.Service, echo.Method, echo.Path));
    }

    [Fact]
    public async Task Query_string_and_authorization_header_are_forwarded()
    {
        var token = factory.Jwt.CreateToken("customer");

        var response = await SendAsync("GET", "/api/products?search=lamp&page=2", token);

        var echo = await response.Content.ReadFromJsonAsync<EchoResponse>();
        Assert.Equal("?search=lamp&page=2", echo!.Query);
        Assert.Equal($"Bearer {token}", echo.Authorization);
    }

    // ---------- things that must never be reachable ----------

    [Theory]
    [InlineData("/api/internal/cart/00000000-0000-0000-0000-000000000000")]
    [InlineData("/internal/cart/00000000-0000-0000-0000-000000000000")]
    [InlineData("/api/cart/%2e%2e/internal/cart/00000000-0000-0000-0000-000000000000")]
    [InlineData("/.well-known/jwks.json")]
    [InlineData("/api/.well-known/openid-configuration")]
    public async Task Internal_and_unlisted_paths_are_not_routed(string path)
    {
        var token = factory.Jwt.CreateToken("customer");

        var response = await SendAsync("GET", path, token);

        if (response.StatusCode == HttpStatusCode.OK)
        {
            // If anything was forwarded, it must not have reached an internal path.
            var echo = await response.Content.ReadFromJsonAsync<EchoResponse>();
            Assert.DoesNotContain("internal", echo!.Path, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".well-known", echo.Path, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    // ---------- authentication at the edge ----------

    [Theory]
    [InlineData("/api/users/me")]
    [InlineData("/api/cart")]
    [InlineData("/api/orders")]
    [InlineData("/api/orders/checkout")]
    [InlineData("/api/payments/order/abc")]
    [InlineData("/api/payments/webhook")] // GET: only POST is public
    public async Task Protected_routes_need_a_token_and_the_backend_is_never_called(string path)
    {
        var backendsBefore = TotalBackendRequests();

        var response = await SendAsync("GET", path, token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(backendsBefore, TotalBackendRequests());
    }

    [Fact]
    public async Task Stripe_webhook_is_forwarded_without_a_token()
    {
        // Payment checks the Stripe-Signature itself (D54); the gateway just passes it through.
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook")
        {
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Stripe-Signature", "t=1,v1=abc");

        var response = await factory.CreateClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var echo = await response.Content.ReadFromJsonAsync<EchoResponse>();
        Assert.Equal(("payment", "POST", "/payments/webhook"), (echo!.Service, echo.Method, echo.Path));
    }

    [Theory]
    [InlineData("/api/products")]
    [InlineData("/api/categories")]
    public async Task Public_routes_work_without_a_token(string path)
    {
        Assert.Equal(HttpStatusCode.OK, (await SendAsync("GET", path, token: null)).StatusCode);
    }

    [Fact]
    public async Task Invalid_token_is_rejected_even_on_public_routes()
    {
        var response = await SendAsync("GET", "/api/products", token: "not.a.valid-token");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("invalid_token", response.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public async Task Auth_routes_accept_a_request_that_carries_a_stale_token()
    {
        // Clients refreshing their session often still send the expired access token.
        var response = await SendAsync("POST", "/api/auth/refresh", token: "expired.or.invalid-token");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---------- response rewriting and tracing ----------

    [Fact]
    public async Task Internal_location_headers_are_rewritten_to_gateway_paths()
    {
        var response = await SendAsync("POST", "/api/products/make-location", factory.Jwt.CreateToken("admin"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("/api/products/42", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Trace_context_is_propagated_to_the_service()
    {
        var traceId = ActivityTraceId.CreateRandom();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/products");
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01");

        var response = await factory.CreateClient().SendAsync(request);

        var echo = await response.Content.ReadFromJsonAsync<EchoResponse>();
        Assert.NotNull(echo!.TraceParent);
        Assert.Equal(traceId.ToString(), echo.TraceParent!.Split('-')[1]); // same trace, new span
    }

    [Fact]
    public async Task Health_endpoints_report_healthy()
    {
        var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
    }

    // ---------- helpers ----------

    private Task<HttpResponseMessage> SendAsync(string method, string path, string? token)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return factory.CreateClient().SendAsync(request);
    }

    private int TotalBackendRequests() => factory.Backends.Values.Sum(b => Volatile.Read(ref b.RequestCount));
}
