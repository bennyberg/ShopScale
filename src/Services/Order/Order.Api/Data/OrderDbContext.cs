using MassTransit;
using Microsoft.EntityFrameworkCore;
using ShopScale.OrderService.Catalog;
using ShopScale.OrderService.Checkout.Saga;
using ShopScale.OrderService.Domain;

namespace ShopScale.OrderService.Data;

public class OrderDbContext(DbContextOptions<OrderDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<ProductCatalogEntry> ProductCatalog => Set<ProductCatalogEntry>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        // MassTransit's transactional outbox + inbox tables (D44).
        builder.AddInboxStateEntity();
        builder.AddOutboxMessageEntity();
        builder.AddOutboxStateEntity();

        // Checkout saga state, table "CheckoutSaga" (D47).
        new CheckoutStateMap().Configure(builder);

        builder.Entity<ProductCatalogEntry>(p =>
        {
            p.ToTable("ProductCatalog");
            p.HasKey(x => x.ProductId);
            p.Property(x => x.ProductId).ValueGeneratedNever(); // Product's id, not ours
            p.Property(x => x.Name).HasMaxLength(200);
            p.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
            p.Property(x => x.RowVersion).IsRowVersion();
        });

        builder.Entity<Order>(o =>
        {
            o.Property(x => x.Status).HasConversion<string>().HasMaxLength(20); // readable in the DB
            o.Property(x => x.IdempotencyKey).HasMaxLength(100);
            o.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
            o.Property(x => x.CancelReason).HasMaxLength(200);
            o.Property(x => x.RowVersion).IsRowVersion();

            // Idempotent checkout (D34): the database guarantees one order per (user, key),
            // even if two identical requests arrive at the same moment.
            o.HasIndex(x => new { x.UserId, x.IdempotencyKey }).IsUnique();
            o.HasIndex(x => new { x.UserId, x.CreatedAt }); // "my orders, newest first"

            // Lines are part of the order: loaded, saved and deleted with it.
            o.OwnsMany(x => x.Lines, line =>
            {
                line.ToTable("OrderLines");
                line.WithOwner().HasForeignKey("OrderId");
                line.HasKey(x => x.Id);
                line.Property(x => x.Name).HasMaxLength(200);
                line.Ignore(x => x.LineTotalCents);
            });
            o.Navigation(x => x.Lines).HasField("_lines");
        });
    }
}
