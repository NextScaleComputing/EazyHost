using EazyHost.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EazyHost.Infrastructure.Data.Configurations;

public sealed class StorageNasConfiguration : IEntityTypeConfiguration<StorageNas>
{
    public void Configure(EntityTypeBuilder<StorageNas> e)
    {
        e.ToTable("StorageNas");
        e.Property(n => n.Name).HasMaxLength(120).IsRequired();
        e.Property(n => n.Host).HasMaxLength(255).IsRequired();
        e.Property(n => n.Username).HasMaxLength(128);
        e.Property(n => n.Password).HasMaxLength(255);
        e.Property(n => n.ApiKey).HasMaxLength(512);
        e.Property(n => n.Location).HasMaxLength(120);
        e.Property(n => n.Description).HasMaxLength(500);
    }
}

public sealed class ClusterStorageLinkConfiguration : IEntityTypeConfiguration<ClusterStorageLink>
{
    public void Configure(EntityTypeBuilder<ClusterStorageLink> e)
    {
        e.ToTable("ClusterStorageLinks");
        e.Property(l => l.StorageName).HasMaxLength(100).IsRequired();
        e.Property(l => l.ExportPath).HasMaxLength(500).IsRequired();
        e.Property(l => l.ContentTypes).HasMaxLength(200);
        e.Property(l => l.ShareUsername).HasMaxLength(128);
        e.Property(l => l.SharePassword).HasMaxLength(255);
        e.Property(l => l.Notes).HasMaxLength(500);

        e.HasOne(l => l.StorageNas)
            .WithMany(n => n.ClusterLinks)
            .HasForeignKey(l => l.StorageNasId)
            .OnDelete(DeleteBehavior.Cascade);

        e.HasOne(l => l.ProxmoxCluster)
            .WithMany(c => c.StorageLinks)
            .HasForeignKey(l => l.ProxmoxClusterId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ProjectConfiguration : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> e)
    {
        e.ToTable("Projects");
        e.Property(p => p.Name).HasMaxLength(120).IsRequired();
        e.Property(p => p.Slug).HasMaxLength(120).IsRequired();
        e.HasIndex(p => p.Slug).IsUnique();
        e.Property(p => p.Code).HasMaxLength(24);
        e.Property(p => p.Description).HasMaxLength(500);

        e.HasOne(p => p.CreatedByUser)
            .WithMany()
            .HasForeignKey(p => p.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ProjectMemberConfiguration : IEntityTypeConfiguration<ProjectMember>
{
    public void Configure(EntityTypeBuilder<ProjectMember> e)
    {
        e.ToTable("ProjectMembers");
        e.HasIndex(m => new { m.ProjectId, m.UserId }).IsUnique();

        e.HasOne(m => m.Project)
            .WithMany(p => p.Members)
            .HasForeignKey(m => m.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        e.HasOne(m => m.User)
            .WithMany()
            .HasForeignKey(m => m.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
