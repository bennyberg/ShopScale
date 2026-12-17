using MassTransit;
using Microsoft.EntityFrameworkCore;
using ShopScale.PaymentService.Domain;

namespace ShopScale.PaymentService.Data;

public class PaymentDbContext(DbContextOptions<PaymentDbContext> options) : DbContext(options)
{
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<ProcessedWebhookEvent> ProcessedWebhookEvents => Set<ProcessedWebhookEvent>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        // MassTransit's transactional outbox + inbox tables (D44).
        builder.AddInboxStateEntity();
        builder.AddOutboxMessageEntity();
        builder.AddOutboxStateEntity();

        builder.Entity<Payment>(p =>
        {
            p.HasKey(x => x.OrderId);
            p.Property(x => x.OrderId).ValueGeneratedNever(); // Order's id
            p.Property(x => x.Currency).HasMaxLength(3);
            p.Property(x => x.Provider).HasMaxLength(10);
            p.Property(x => x.ProviderPaymentId).HasMaxLength(255);
            p.Property(x => x.ClientSecret).HasMaxLength(255);
            p.Property(x => x.CheckoutTraceParent).HasMaxLength(64);
            p.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            p.Property(x => x.FailureReason).HasMaxLength(500);
            p.Property(x => x.RowVersion).IsRowVersion();
            p.HasIndex(x => x.ProviderPaymentId).IsUnique(); // webhooks find the payment by it
        });

        builder.Entity<ProcessedWebhookEvent>(e =>
        {
            e.HasKey(x => x.EventId);
            e.Property(x => x.EventId).HasMaxLength(255);
            e.Property(x => x.Type).HasMaxLength(100);
        });
    }
}
