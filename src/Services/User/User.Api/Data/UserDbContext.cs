using MassTransit;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using ShopScale.User.Api.Domain;

namespace ShopScale.User.Api.Data;

/// <summary>
/// EF Core DbContext. IdentityDbContext adds the Identity tables (AspNetUsers, AspNetRoles, ...);
/// we add our own RefreshTokens table and MassTransit's outbox tables on top.
/// </summary>
public class UserDbContext(DbContextOptions<UserDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder); // configures the Identity tables

        // MassTransit's transactional outbox + inbox tables (D44): user events are saved in the
        // same transaction as the user, then sent to RabbitMQ.
        builder.AddInboxStateEntity();
        builder.AddOutboxMessageEntity();
        builder.AddOutboxStateEntity();

        builder.Entity<AppUser>(u =>
        {
            u.Property(x => x.Name).HasMaxLength(200);
            u.Property(x => x.ContactVersion).HasDefaultValue(1L); // existing users start at 1
        });

        builder.Entity<RefreshToken>(t =>
        {
            t.HasKey(x => x.Id);
            t.Property(x => x.TokenHash).HasMaxLength(64); // hex SHA-256
            t.HasIndex(x => x.TokenHash).IsUnique();
            t.HasIndex(x => x.FamilyId);
            t.Property(x => x.Version).IsRowVersion();
            t.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
