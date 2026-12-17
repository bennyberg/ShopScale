using MassTransit;
using Microsoft.EntityFrameworkCore;
using ShopScale.NotificationService.Domain;

namespace ShopScale.NotificationService.Data;

public class NotificationDbContext(DbContextOptions<NotificationDbContext> options) : DbContext(options)
{
    public DbSet<UserContact> UserContacts => Set<UserContact>();
    public DbSet<NotificationLogEntry> NotificationLog => Set<NotificationLogEntry>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        // MassTransit's inbox (deduplication by MessageId) + outbox tables (D44).
        builder.AddInboxStateEntity();
        builder.AddOutboxMessageEntity();
        builder.AddOutboxStateEntity();

        builder.Entity<UserContact>(c =>
        {
            c.HasKey(x => x.UserId);
            c.Property(x => x.UserId).ValueGeneratedNever(); // User's id
            c.Property(x => x.Email).HasMaxLength(256);
            c.Property(x => x.Phone).HasMaxLength(32);
            c.Property(x => x.Name).HasMaxLength(200);
            c.Property(x => x.RowVersion).IsRowVersion();
        });

        builder.Entity<NotificationLogEntry>(n =>
        {
            n.ToTable("NotificationLog");
            n.HasKey(x => x.Id);
            n.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
            n.Property(x => x.Email).HasMaxLength(256);
            n.Property(x => x.SmsPhone).HasMaxLength(32);
            n.HasIndex(x => new { x.Kind, x.OrderId }).IsUnique();
        });
    }
}
