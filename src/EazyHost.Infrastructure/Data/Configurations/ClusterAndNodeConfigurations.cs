using EazyHost.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EazyHost.Infrastructure.Data.Configurations;

public sealed class ProxmoxClusterConfiguration : IEntityTypeConfiguration<ProxmoxCluster>
{
    public void Configure(EntityTypeBuilder<ProxmoxCluster> e)
    {
        e.Property(c => c.Name).HasMaxLength(100).IsRequired();
        e.Property(c => c.Slug).HasMaxLength(100).IsRequired();
        e.HasIndex(c => c.Slug).IsUnique();
        e.Property(c => c.Location).HasMaxLength(120);
        e.Property(c => c.Description).HasMaxLength(500);
    }
}

public sealed class ClusterUserAccessConfiguration : IEntityTypeConfiguration<ClusterUserAccess>
{
    public void Configure(EntityTypeBuilder<ClusterUserAccess> e)
    {
        e.HasIndex(a => new { a.ProxmoxClusterId, a.UserId }).IsUnique();

        e.HasOne(a => a.ProxmoxCluster)
            .WithMany(c => c.UserAccesses)
            .HasForeignKey(a => a.ProxmoxClusterId)
            .OnDelete(DeleteBehavior.Cascade);

        e.HasOne(a => a.User)
            .WithMany()
            .HasForeignKey(a => a.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ProxmoxNodeConfiguration : IEntityTypeConfiguration<ProxmoxNode>
{
    public void Configure(EntityTypeBuilder<ProxmoxNode> e)
    {
        e.Property(n => n.Name).HasMaxLength(100).IsRequired();
        e.Property(n => n.Host).HasMaxLength(255).IsRequired();
        e.Property(n => n.NodeName).HasMaxLength(64).IsRequired();
        e.Property(n => n.Username).HasMaxLength(128);
        e.Property(n => n.Password).HasMaxLength(255);
        e.Property(n => n.ApiTokenId).HasMaxLength(200);
        e.Property(n => n.ApiTokenSecret).HasMaxLength(255);
        e.Property(n => n.StoragePool).HasMaxLength(100);
        e.Property(n => n.BridgeName).HasMaxLength(64);
        e.Property(n => n.DockerAgentUrl).HasMaxLength(255);
        e.Property(n => n.DockerStacksPath).HasMaxLength(255);
        e.Property(n => n.DockerBaseDomain).HasMaxLength(255);
        e.Property(n => n.DockerProxyNetwork).HasMaxLength(100);
        e.Property(n => n.SshUsername).HasMaxLength(128);
        e.Property(n => n.MigrationStagingPath).HasMaxLength(500);
        e.Property(n => n.LastHealthError).HasMaxLength(1000);

        e.HasOne(n => n.ProxmoxCluster)
            .WithMany(c => c.Nodes)
            .HasForeignKey(n => n.ProxmoxClusterId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class OsTemplateConfiguration : IEntityTypeConfiguration<OsTemplate>
{
    public void Configure(EntityTypeBuilder<OsTemplate> e)
    {
        e.Property(t => t.Name).HasMaxLength(100).IsRequired();
        e.Property(t => t.Slug).HasMaxLength(100).IsRequired();
        e.HasIndex(t => new { t.ProxmoxClusterId, t.Slug }).IsUnique();
        e.Property(t => t.DefaultUsername).HasMaxLength(64);
        e.Property(t => t.TemplatePath).HasMaxLength(500);
        e.Property(t => t.IconKey).HasMaxLength(64);
        e.Property(t => t.OsVersion).HasMaxLength(64);
        e.Property(t => t.Edition).HasMaxLength(100);
        e.Property(t => t.LicenseMonthlyPrice).HasPrecision(18, 2);

        e.HasOne(t => t.ProxmoxCluster)
            .WithMany(c => c.OsTemplates)
            .HasForeignKey(t => t.ProxmoxClusterId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class OsTemplateNodeReplicaConfiguration : IEntityTypeConfiguration<OsTemplateNodeReplica>
{
    public void Configure(EntityTypeBuilder<OsTemplateNodeReplica> e)
    {
        e.ToTable("OsTemplateNodeReplicas");
        e.HasIndex(r => new { r.OsTemplateId, r.ProxmoxNodeId }).IsUnique();
        e.Property(r => r.LastError).HasMaxLength(2000);

        e.HasOne(r => r.OsTemplate)
            .WithMany(t => t.NodeReplicas)
            .HasForeignKey(r => r.OsTemplateId)
            .OnDelete(DeleteBehavior.Cascade);

        e.HasOne(r => r.ProxmoxNode)
            .WithMany()
            .HasForeignKey(r => r.ProxmoxNodeId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class VmPlanConfiguration : IEntityTypeConfiguration<VmPlan>
{
    public void Configure(EntityTypeBuilder<VmPlan> e)
    {
        e.Property(p => p.Name).HasMaxLength(100).IsRequired();
        e.Property(p => p.Slug).HasMaxLength(100).IsRequired();
        e.HasIndex(p => p.Slug).IsUnique();
        e.Property(p => p.MonthlyPrice).HasPrecision(18, 2);
    }
}
