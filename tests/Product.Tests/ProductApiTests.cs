using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ShopScale.ProductService.Contracts;

namespace ShopScale.Product.Tests;

public partial class ProductApiTests(ProductApiFactory factory) : IClassFixture<ProductApiFactory>
{
    private readonly HttpClient _anonymous = factory.CreateClient();
    private readonly HttpClient _admin = Authorized(factory, "admin", "customer");
    private readonly HttpClient _customer = Authorized(factory, "customer");

    // ---------- catalog browsing ----------

    [Fact]
    public async Task List_filters_by_category_and_search_and_pages()
    {
        var tag = Unique();
        var books = await CreateCategoryAsync($"books-{tag}");
        var games = await CreateCategoryAsync($"games-{tag}");
        await CreateProductAsync($"Alpha {tag}", books.Id);
        await CreateProductAsync($"Beta {tag}", books.Id, games.Id);
        await CreateProductAsync($"Gamma {tag}", games.Id);

        var inBooks = await ListAsync($"?category=books-{tag}");
        Assert.Equal([$"Alpha {tag}", $"Beta {tag}"], inBooks.Items.Select(p => p.Name));

        var search = await ListAsync($"?search=gAmMa {tag}");
        Assert.Equal($"Gamma {tag}", Assert.Single(search.Items).Name);

        var page2 = await ListAsync($"?search={tag}&page=2&pageSize=2");
        Assert.Equal(3, page2.TotalCount);
        Assert.Equal($"Gamma {tag}", Assert.Single(page2.Items).Name);
    }

    [Fact]
    public async Task Search_treats_like_wildcards_as_plain_text()
    {
        var tag = Unique();
        await CreateProductAsync($"Sale 50% {tag}");
        await CreateProductAsync($"Sale 500 {tag}");

        var result = await ListAsync($"?search={Uri.EscapeDataString("50%")} {tag}");

        Assert.Equal($"Sale 50% {tag}", Assert.Single(result.Items).Name);
    }

    [Fact]
    public async Task Ids_returns_only_the_requested_existing_products()
    {
        var a = await CreateProductAsync($"Batch A {Unique()}");
        var b = await CreateProductAsync($"Batch B {Unique()}");
        await CreateProductAsync($"Batch C {Unique()}");
        var deleted = await CreateProductAsync($"Batch D {Unique()}");
        await _admin.DeleteAsync($"/products/{deleted.Id}");

        var result = await ListAsync($"?ids={a.Id},{b.Id},{deleted.Id},{Guid.NewGuid()}&pageSize=100");

        Assert.Equal(new HashSet<Guid> { a.Id, b.Id }, result.Items.Select(p => p.Id).ToHashSet());
    }

    [Fact]
    public async Task Invalid_id_in_ids_returns_400()
    {
        var response = await _anonymous.GetAsync("/products?ids=not-a-guid");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Invalid_page_size_returns_400()
    {
        var response = await _anonymous.GetAsync("/products?pageSize=500");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---------- authorization ----------

    [Fact]
    public async Task Create_requires_an_admin()
    {
        var request = NewProduct("Nope");

        Assert.Equal(HttpStatusCode.Unauthorized, (await _anonymous.PostAsJsonAsync("/products", request)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _customer.PostAsJsonAsync("/products", request)).StatusCode);
    }

    // ---------- admin product management ----------

    [Fact]
    public async Task Create_then_get_returns_the_product_with_stock()
    {
        var category = await CreateCategoryAsync($"cat-{Unique()}");
        var created = await CreateProductAsync("Desk Lamp", category.Id, initialStock: 7);

        var fetched = await _anonymous.GetFromJsonAsync<ProductResponse>($"/products/{created.Id}");

        Assert.Equal("Desk Lamp", fetched!.Name);
        Assert.Equal(1999, fetched.PriceCents);
        Assert.Equal("USD", fetched.Currency);
        Assert.Equal(7, fetched.Available);
        Assert.Equal(category.Slug, Assert.Single(fetched.Categories).Slug);
    }

    [Fact]
    public async Task Create_with_unknown_category_returns_400()
    {
        var response = await _admin.PostAsJsonAsync("/products", NewProduct("X", Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Update_replaces_fields_and_categories()
    {
        var oldCategory = await CreateCategoryAsync($"old-{Unique()}");
        var newCategory = await CreateCategoryAsync($"new-{Unique()}");
        var product = await CreateProductAsync("Old name", oldCategory.Id);

        var response = await _admin.PutAsJsonAsync($"/products/{product.Id}",
            new UpdateProductRequest("New name", "Better", 2500, "USD", [newCategory.Id]));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<ProductResponse>();
        Assert.Equal("New name", updated!.Name);
        Assert.Equal(2500, updated.PriceCents);
        Assert.Equal(newCategory.Id, Assert.Single(updated.Categories).Id);
    }

    [Fact]
    public async Task Delete_is_soft_and_idempotent()
    {
        var tag = Unique();
        var product = await CreateProductAsync($"Doomed {tag}");

        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"/products/{product.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"/products/{product.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await _anonymous.GetAsync($"/products/{product.Id}")).StatusCode);
        Assert.Empty((await ListAsync($"?search={tag}")).Items);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.DeleteAsync($"/products/{Guid.NewGuid()}")).StatusCode);
    }

    // ---------- stock ----------

    [Fact]
    public async Task Set_stock_sets_the_available_quantity()
    {
        var product = await CreateProductAsync("Stocked", initialStock: 3);

        var response = await _admin.PutAsJsonAsync($"/products/{product.Id}/stock", new SetStockRequest(42));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stock = await response.Content.ReadFromJsonAsync<StockResponse>();
        Assert.Equal(42, stock!.Available);
        Assert.Equal(0, stock.Reserved);
        Assert.Equal(42, (await _anonymous.GetFromJsonAsync<ProductResponse>($"/products/{product.Id}"))!.Available);
    }

    [Fact]
    public async Task Negative_stock_returns_400()
    {
        var product = await CreateProductAsync("Stocked");

        var response = await _admin.PutAsJsonAsync($"/products/{product.Id}/stock", new SetStockRequest(-1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---------- categories ----------

    [Fact]
    public async Task Duplicate_or_invalid_category_slug_is_rejected()
    {
        var slug = $"dup-{Unique()}";
        await CreateCategoryAsync(slug);

        var duplicate = await _admin.PostAsJsonAsync("/categories", new CreateCategoryRequest("Again", slug));
        var invalid = await _admin.PostAsJsonAsync("/categories", new CreateCategoryRequest("Bad", "Not A Slug"));

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task Deleting_a_category_keeps_its_products()
    {
        var category = await CreateCategoryAsync($"temp-{Unique()}");
        var product = await CreateProductAsync("Survivor", category.Id);

        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"/categories/{category.Id}")).StatusCode);

        var fetched = await _anonymous.GetFromJsonAsync<ProductResponse>($"/products/{product.Id}");
        Assert.Empty(fetched!.Categories);
        var categories = await _anonymous.GetFromJsonAsync<List<CategoryResponse>>("/categories");
        Assert.DoesNotContain(categories!, c => c.Id == category.Id);
    }

    [Fact]
    public async Task Health_endpoints_report_healthy()
    {
        Assert.Equal(HttpStatusCode.OK, (await _anonymous.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _anonymous.GetAsync("/health/ready")).StatusCode);
    }

    // ---------- helpers ----------

    private static HttpClient Authorized(ProductApiFactory factory, params string[] roles)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.CreateToken(roles));
        return client;
    }

    private static string Unique() => Guid.NewGuid().ToString("N")[..8];

    private static CreateProductRequest NewProduct(string name, params Guid[] categoryIds) =>
        new(name, "Test product", 1999, "USD", categoryIds, InitialStock: 0);

    private async Task<CategoryResponse> CreateCategoryAsync(string slug)
    {
        var response = await _admin.PostAsJsonAsync("/categories", new CreateCategoryRequest(slug, slug));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CategoryResponse>())!;
    }

    private async Task<ProductResponse> CreateProductAsync(string name, params Guid[] categoryIds) =>
        await CreateProductAsync(name, initialStock: 0, categoryIds);

    private async Task<ProductResponse> CreateProductAsync(string name, Guid categoryId, int initialStock) =>
        await CreateProductAsync(name, initialStock, [categoryId]);

    private async Task<ProductResponse> CreateProductAsync(string name, int initialStock, params Guid[] categoryIds)
    {
        var response = await _admin.PostAsJsonAsync("/products", NewProduct(name, categoryIds) with { InitialStock = initialStock });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ProductResponse>())!;
    }

    private async Task<PagedResponse<ProductResponse>> ListAsync(string query) =>
        (await _anonymous.GetFromJsonAsync<PagedResponse<ProductResponse>>($"/products{query}"))!;
}
