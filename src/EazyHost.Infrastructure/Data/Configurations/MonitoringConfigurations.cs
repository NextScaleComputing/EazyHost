using EazyHost.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EazyHost.Infrastructure.Data.Configurations;

public sealed class NodeHealthSnapshotConfiguration : IEntityTypeConfiguration<NodeHealthSnapshot>
{
    public void Configure(EntityTypeBuilder<NodeHealthSnapshot> e)
    {
        e.ToTable("NodeHealthSnapshots");
        e.Property(s => s.ErrorMessage).HasMaxLength(1000);
        e.HasIndex(s => new { s.ProxmoxNodeId, s.RecordedAtUtc });
        e.HasIndex(s => s.RecordedAtUtc);

        e.HasOne(s => s.ProxmoxNode)
            .WithMany(n => n.HealthSnapshots)
            .HasForeignKey(s => s.ProxmoxNodeId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class AlertRuleConfiguration : IEntityTypeConfiguration<AlertRule>
{
    public void Configure(EntityTypeBuilder<AlertRule> e)
    {
        e.ToTable("AlertRules");
        e.Property(r => r.Name).HasMaxLength(120).IsRequired();
        e.HasIndex(r => r.RuleType);
    }
}

public sealed class AlertChannelConfiguration : IEntityTypeConfiguration<AlertChannel>
{
    public void Configure(EntityTypeBuilder<AlertChannel> e)
    {
        e.ToTable("AlertChannels");
        e.Property(c => c.Name).HasMaxLength(120).IsRequired();
        e.Property(c => c.EncryptedWebhookUrl).HasMaxLength(2000).IsRequired();
        e.Property(c => c.EncryptedSigningSecret).HasMaxLength(2000);
        e.Property(c => c.LastError).HasMaxLength(1000);
    }
}

public sealed class AlertIncidentConfiguration : IEntityTypeConfiguration<AlertIncident>
{
    public void Configure(EntityTypeBuilder<AlertIncident> e)
    {
        e.ToTable("AlertIncidents");
        e.Property(i => i.TargetName).HasMaxLength(160).IsRequired();
        e.Property(i => i.TargetUserId).HasMaxLength(255);
        e.Property(i => i.Title).HasMaxLength(200).IsRequired();
        e.Property(i => i.Message).HasMaxLength(2000).IsRequired();
        e.Property(i => i.DeduplicationKey).HasMaxLength(200).IsRequired();
        e.Property(i => i.AcknowledgedBy).HasMaxLength(255);
        e.Property(i => i.ResolvedBy).HasMaxLength(255);

        e.HasIndex(i => new { i.DeduplicationKey, i.Status });
        e.HasIndex(i => new { i.Status, i.OpenedAtUtc });
        e.HasIndex(i => new { i.TargetType, i.TargetId });
        e.HasIndex(i => i.TargetUserId);

        e.HasOne(i => i.AlertRule)
            .WithMany(r => r.Incidents)
            .HasForeignKey(i => i.AlertRuleId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
