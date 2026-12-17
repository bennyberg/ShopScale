using System.Net;
using System.Net.Http.Json;
using MassTransit.Testing;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.Contracts.Products;
using ShopScale.ProductService.Contracts;

namespace ShopScale.Product.Tests;

// Events Product publishes (DESIGN.md §8, D43). They leave through the outbox, so seeing them
// here also shows the outbox worked: saved with the change, then sent.
public partial class ProductApiTests
{
    private ITestHarness Harness => factory.Services.GetRequiredService<ITestHarness>();

    [Fact]
    public async Task Create_update_and_delete_publish_events_with_increasing_versions()
    {
        var product = await CreateProductAsync($"Evented {Unique()}");

        var created = await PublishedAsync<ProductCreated>(m => m.ProductId == product.Id);
        Assert.Equal((product.Name, 1999L, "USD"), (created.Name, created.PriceCents, created.Currency));

        var update = new UpdateProductRequest("Renamed", null, 2500, "USD", null);
        Assert.Equal(HttpStatusCode.OK, (await _admin.PutAsJsonAsync($"/products/{product.Id}", update)).StatusCode);
        var updated = await PublishedAsync<ProductUpdated>(m => m.ProductId == product.Id);
        Assert.Equal(("Renamed", 2500L), (updated.Name, updated.PriceCents));
        Assert.True(updated.Version > created.Version);

        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"/products/{product.Id}")).StatusCode);
        var deleted = await PublishedAsync<ProductDeleted>(m => m.ProductId == product.Id);
        Assert.True(deleted.Version > updated.Version);
    }

    [Fact]
    public async Task Failed_change_publishes_nothing()
    {
        var invalid = NewProduct("") with { Currency = "usd" };
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PostAsJsonAsync("/products", invalid)).StatusCode);

        var missing = Guid.NewGuid();
        var update = new UpdateProductRequest("Ghost", null, 1, "USD", null);
        Assert.Equal(HttpStatusCode.NotFound, (await _admin.PutAsJsonAsync($"/products/{missing}", update)).StatusCode);

        Assert.False(await Harness.Published.Any<ProductUpdated>(x => x.Context.Message.ProductId == missing));
    }

    [Fact]
    public async Task Republish_sends_current_state_of_every_product_and_is_admin_only()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _customer.PostAsync("/products/republish", null)).StatusCode);

        var live = await CreateProductAsync($"Live {Unique()}");
        var gone = await CreateProductAsync($"Gone {Unique()}");
        await _admin.DeleteAsync($"/products/{gone.Id}");

        var response = await _admin.PostAsync("/products/republish", null);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        // A live product is republished as ProductUpdated with its unchanged version...
        var created = await PublishedAsync<ProductCreated>(m => m.ProductId == live.Id);
        var republished = await PublishedAsync<ProductUpdated>(m => m.ProductId == live.Id);
        Assert.Equal(created.Version, republished.Version);

        // ...and a deleted one as ProductDeleted, so a rebuilt projection learns it's gone.
        Assert.True(await Harness.Published.Any<ProductDeleted>(x => x.Context.Message.ProductId == gone.Id));
    }

    private async Task<T> PublishedAsync<T>(Func<T, bool> match) where T : class
    {
        var message = await Harness.Published.SelectAsync<T>(x => match(x.Context.Message)).FirstOrDefault();
        Assert.True(message is not null, $"No {typeof(T).Name} was published.");
        return message.Context.Message;
    }
}
