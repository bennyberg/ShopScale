using MassTransit;
using Microsoft.EntityFrameworkCore;
using ShopScale.ProductService.Domain;

namespace ShopScale.ProductService.Data;

public class ProductDbContext(DbContextOptions<ProductDbContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Inventory> Inventory => Set<Inventory>();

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
