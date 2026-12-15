using EazyHost.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EazyHost.Infrastructure.Data.Configurations;

public sealed class DockerRegistryConfiguration : IEntityTypeConfiguration<DockerRegistry>
{
    public void Configure(EntityTypeBuilder<DockerRegistry> e)
    {
        e.ToTable("DockerRegistries");
        e.Property(r => r.Name).HasMaxLength(120).IsRequired();
        e.Property(r => r.ServerUrl).HasMaxLength(255).IsRequired();
        e.Property(r => r.Username).HasMaxLength(128).IsRequired();
        e.Property(r => r.EncryptedPassword).HasMaxLength(2000).IsRequired();
        e.Property(r => r.Description).HasMaxLength(500);
    }
}

public sealed class DockerAppTemplateConfiguration : IEntityTypeConfiguration<DockerAppTemplate>
{
    public void Configure(EntityTypeBuilder<DockerAppTemplate> e)
    {
        e.ToTable("DockerAppTemplates");
        e.Property(t => t.Name).HasMaxLength(120).IsRequired();
        e.Property(t => t.Slug).HasMaxLength(120).IsRequired();
        e.HasIndex(t => t.Slug).IsUnique();
        e.Property(t => t.Category).HasMaxLength(64).IsRequired();
        e.Property(t => t.Description).HasMaxLength(1000);
        e.Property(t => t.IconKey).HasMaxLength(64);
        e.Property(t => t.IconUrl).HasMaxLength(500);
        e.Property(t => t.Version).HasMaxLength(64);
        e.Property(t => t.SourceUrl).HasMaxLength(500);
        e.Property(t => t.DefaultServiceName).HasMaxLength(120);

        e.HasOne(t => t.DefaultRegistry)
            .WithMany()
            .HasForeignKey(t => t.DefaultRegistryId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class DockerAppVariableConfiguration : IEntityTypeConfiguration<DockerAppVariable>
{
    public void Configure(EntityTypeBuilder<DockerAppVariable> e)
    {
        e.ToTable("DockerAppVariables");
        e.Property(v => v.Key).HasMaxLength(120).IsRequired();
        e.Property(v => v.Label).HasMaxLength(150).IsRequired();
        e.Property(v => v.Description).HasMaxLength(500);
        e.Property(v => v.DefaultValue).HasMaxLength(500);
        e.Property(v => v.OptionsJson).HasMaxLength(2000);
        e.HasIndex(v => new { v.DockerAppTemplateId, v.Key }).IsUnique();

        e.HasOne(v => v.Template)
            .WithMany(t => t.Variables)
            .HasForeignKey(v => v.DockerAppTemplateId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class DockerAppInstanceConfiguration : IEntityTypeConfiguration<DockerAppInstance>
{
    public void Configure(EntityTypeBuilder<DockerAppInstance> e)
    {
        e.ToTable("DockerAppInstances");
        e.Property(i => i.Name).HasMaxLength(120).IsRequired();
        e.Property(i => i.StackSlug).HasMaxLength(80).IsRequired();
        e.HasIndex(i => new { i.DockerHostNodeId, i.StackSlug }).IsUnique();
        e.Property(i => i.AssignedPortsJson).HasMaxLength(1000);
        e.Property(i => i.DomainName).HasMaxLength(255);
        e.Property(i => i.LastError).HasMaxLength(2000);

        e.HasOne(i => i.Project)
            .WithMany(p => p.DockerAppInstances)
            .HasForeignKey(i => i.ProjectId)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(i => i.DockerHostNode)
            .WithMany(n => n.DockerAppInstances)
            .HasForeignKey(i => i.DockerHostNodeId)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(i => i.Template)
            .WithMany(t => t.Instances)
            .HasForeignKey(i => i.TemplateId)
            .OnDelete(DeleteBehavior.SetNull);

        e.HasOne(i => i.Registry)
            .WithMany()
            .HasForeignKey(i => i.RegistryId)
            .OnDelete(DeleteBehavior.SetNull);

        e.HasOne(i => i.DeployedByUser)
            .WithMany()
            .HasForeignKey(i => i.DeployedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DockerAppJobConfiguration : IEntityTypeConfiguration<DockerAppJob>
{
    public void Configure(EntityTypeBuilder<DockerAppJob> e)
    {
        e.ToTable("DockerAppJobs");
        e.Property(j => j.TriggeredByUserId).HasMaxLength(255);
        e.Property(j => j.ErrorMessage).HasMaxLength(2000);

        e.HasOne(j => j.Instance)
            .WithMany(i => i.Jobs)
            .HasForeignKey(j => j.DockerAppInstanceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
