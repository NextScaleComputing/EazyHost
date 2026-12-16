using EazyHost.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EazyHost.Infrastructure.Data.Configurations;

public sealed class McpApiKeyConfiguration : IEntityTypeConfiguration<McpApiKey>
{
    public void Configure(EntityTypeBuilder<McpApiKey> e)
    {
        e.ToTable("McpApiKeys");

        e.Property(k => k.UserId).HasMaxLength(255).IsRequired();
        e.Property(k => k.Name).HasMaxLength(120).IsRequired();
        e.Property(k => k.KeyPrefix).HasMaxLength(24).IsRequired();
        e.Property(k => k.KeyHash).HasMaxLength(64).IsRequired();
        e.Property(k => k.LastUsedIp).HasMaxLength(64);

        e.HasIndex(k => k.KeyHash).IsUnique();
        e.HasIndex(k => new { k.UserId, k.IsActive });

        e.HasOne(k => k.User)
            .WithMany()
            .HasForeignKey(k => k.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
