using MassTransit;
using Microsoft.EntityFrameworkCore;
using ShopScale.ProductService.Domain;

namespace ShopScale.ProductService.Data;

public class ProductDbContext(DbContextOptions<ProductDbContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Inventory> Inventory => Set<Inventory>();
    public DbSet<StockReservation> StockReservations => Set<StockReservation>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        // MassTransit's transactional outbox + inbox tables (D44).
        builder.AddInboxStateEntity();
        builder.AddOutboxMessageEntity();
        builder.AddOutboxStateEntity();

        builder.Entity<Product>(p =>
        {
            p.Property(x => x.Name).HasMaxLength(200);
            p.Property(x => x.Description).HasMaxLength(4000);
            p.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
            p.ToTable(t => t.HasCheckConstraint("CK_Products_PriceCents", "\"PriceCents\" >= 0"));

            // Many-to-many: EF creates the join table; we only name it.
            p.HasMany(x => x.Categories).WithMany(c => c.Products).UsingEntity("ProductCategories");

            p.HasOne(x => x.Inventory).WithOne().HasForeignKey<Inventory>(i => i.ProductId);

            // Most queries filter out deleted products.
            p.HasIndex(x => x.IsDeleted);
        });

        builder.Entity<Category>(c =>
        {
            c.Property(x => x.Name).HasMaxLength(100);
            c.Property(x => x.Slug).HasMaxLength(100);
            c.HasIndex(x => x.Slug).IsUnique();
        });

        builder.Entity<StockReservation>(r =>
        {
            r.HasKey(x => x.OrderId);
            r.Property(x => x.OrderId).ValueGeneratedNever(); // Order's id
            r.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            // Small lists that are only ever read with their reservation: one jsonb column each.
            r.OwnsMany(x => x.Items, i => i.ToJson());
            r.OwnsMany(x => x.ShortItems, i => i.ToJson());
        });

        builder.Entity<Inventory>(i =>
        {
            i.HasKey(x => x.ProductId);
            i.Property(x => x.RowVersion).IsRowVersion();
            i.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Inventory_Available", "\"Available\" >= 0");
                t.HasCheckConstraint("CK_Inventory_Reserved", "\"Reserved\" >= 0");
            });
        });
    }
}
