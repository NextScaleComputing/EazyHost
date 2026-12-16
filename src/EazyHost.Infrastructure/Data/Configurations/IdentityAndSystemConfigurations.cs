using EazyHost.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EazyHost.Infrastructure.Data.Configurations;

public sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> e)
    {
        e.Property(u => u.FullName).HasMaxLength(150);
        e.Property(u => u.CreditBalance).HasPrecision(18, 2);
    }
}

public sealed class OAuthServerConfiguration : IEntityTypeConfiguration<OAuthServer>
{
    public void Configure(EntityTypeBuilder<OAuthServer> e)
    {
        e.ToTable("OAuthServers");
        e.Property(o => o.Name).HasMaxLength(120).IsRequired();
        e.Property(o => o.Slug).HasMaxLength(100).IsRequired();
        e.HasIndex(o => o.Slug).IsUnique();
        e.Property(o => o.TenantId).HasMaxLength(128);
        e.Property(o => o.ClientId).HasMaxLength(255).IsRequired();
        e.Property(o => o.ClientSecretEncrypted).HasMaxLength(2048).IsRequired();
        e.Property(o => o.DiscoveryUrl).HasMaxLength(512);
        e.Property(o => o.AuthorizationEndpoint).HasMaxLength(512).IsRequired();
        e.Property(o => o.TokenEndpoint).HasMaxLength(512).IsRequired();
        e.Property(o => o.UserInfoEndpoint).HasMaxLength(512);
        e.Property(o => o.Scopes).HasMaxLength(500).IsRequired();
        e.Property(o => o.EmailClaim).HasMaxLength(64).IsRequired();
        e.Property(o => o.NameClaim).HasMaxLength(64).IsRequired();
        e.Property(o => o.SubjectClaim).HasMaxLength(64).IsRequired();
        e.Property(o => o.DefaultRole).HasMaxLength(64).IsRequired();
        e.Property(o => o.AllowedDomains).HasMaxLength(500);
    }
}

public sealed class SystemLogConfiguration : IEntityTypeConfiguration<SystemLog>
{
    public void Configure(EntityTypeBuilder<SystemLog> e)
    {
        e.ToTable("SystemLogs");
        e.Property(l => l.Level).HasMaxLength(16).IsRequired();
        e.Property(l => l.Category).HasMaxLength(32).IsRequired();
        e.Property(l => l.Action).HasMaxLength(120).IsRequired();
        e.Property(l => l.Message).HasMaxLength(1000).IsRequired();
        e.Property(l => l.UserId).HasMaxLength(255);
        e.Property(l => l.UserName).HasMaxLength(150);
        e.Property(l => l.EntityType).HasMaxLength(40);
        e.Property(l => l.EntityId).HasMaxLength(64);
        e.Property(l => l.HttpMethod).HasMaxLength(12);
        e.Property(l => l.RequestPath).HasMaxLength(256);
        e.Property(l => l.IpAddress).HasMaxLength(64);
        e.Property(l => l.Source).HasMaxLength(24).IsRequired();
        e.HasIndex(l => l.CreatedAtUtc);
        e.HasIndex(l => new { l.Level, l.CreatedAtUtc });
        e.HasIndex(l => new { l.Category, l.CreatedAtUtc });
        e.HasIndex(l => new { l.UserId, l.CreatedAtUtc });
    }
}
