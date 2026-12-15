using EazyHost.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EazyHost.Infrastructure.Data.Configurations;

public sealed class VmProvisioningScriptConfiguration : IEntityTypeConfiguration<VmProvisioningScript>
{
    public void Configure(EntityTypeBuilder<VmProvisioningScript> e)
    {
        e.ToTable("VmProvisioningScripts");
        e.Property(s => s.Name).HasMaxLength(150).IsRequired();
        e.Property(s => s.Slug).HasMaxLength(120).IsRequired();
        e.HasIndex(s => s.Slug).IsUnique();
        e.Property(s => s.Category).HasMaxLength(64).IsRequired();
        e.Property(s => s.Description).HasMaxLength(1000);
        e.Property(s => s.IconKey).HasMaxLength(64);
    }
}

public sealed class VmProvisioningScriptVariantConfiguration : IEntityTypeConfiguration<VmProvisioningScriptVariant>
{
    public void Configure(EntityTypeBuilder<VmProvisioningScriptVariant> e)
    {
        e.ToTable("VmProvisioningScriptVariants");
        e.Property(v => v.DistroKey).HasMaxLength(32).IsRequired();
        e.HasIndex(v => new { v.ScriptId, v.DistroKey }).IsUnique();

        e.HasOne(v => v.Script)
            .WithMany(s => s.Variants)
            .HasForeignKey(v => v.ScriptId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class VmScriptExecutionConfiguration : IEntityTypeConfiguration<VmScriptExecution>
{
    public void Configure(EntityTypeBuilder<VmScriptExecution> e)
    {
        e.ToTable("VmScriptExecutions");
        e.Property(x => x.ScriptNameSnapshot).HasMaxLength(150).IsRequired();
        e.Property(x => x.DetectedDistro).HasMaxLength(64);
        e.Property(x => x.TargetHost).HasMaxLength(255).IsRequired();
        e.Property(x => x.SshUsername).HasMaxLength(128).IsRequired();
        e.Property(x => x.ErrorMessage).HasMaxLength(2000);
        e.Property(x => x.TriggeredByUserId).HasMaxLength(255);
        e.HasIndex(x => new { x.Status, x.CreatedAt });
        e.HasIndex(x => new { x.VirtualMachineId, x.CreatedAt });

        e.HasOne(x => x.VirtualMachine)
            .WithMany(v => v.ScriptExecutions)
            .HasForeignKey(x => x.VirtualMachineId)
            .OnDelete(DeleteBehavior.Cascade);

        e.HasOne(x => x.Script)
            .WithMany(s => s.Executions)
            .HasForeignKey(x => x.ScriptId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class VmMigrationJobConfiguration : IEntityTypeConfiguration<VmMigrationJob>
{
    public void Configure(EntityTypeBuilder<VmMigrationJob> e)
    {
        e.ToTable("VmMigrationJobs");
        e.Property(j => j.SourceExternalVmId).HasMaxLength(100).IsRequired();
        e.Property(j => j.SourceVmName).HasMaxLength(150).IsRequired();
        e.Property(j => j.TargetVmName).HasMaxLength(150).IsRequired();
        e.Property(j => j.TargetStorage).HasMaxLength(100).IsRequired();
        e.Property(j => j.TargetBridge).HasMaxLength(64).IsRequired();
        e.Property(j => j.StagingPath).HasMaxLength(500).IsRequired();
        e.Property(j => j.StatusMessage).HasMaxLength(500);
        e.Property(j => j.ExportSessionId).HasMaxLength(100);
        e.Property(j => j.TriggeredByUserId).HasMaxLength(255);
        e.Property(j => j.ErrorMessage).HasMaxLength(2000);
        e.HasIndex(j => new { j.Status, j.CreatedAt });
        e.HasIndex(j => new { j.SourceVirtualMachineId, j.CreatedAt });

        e.HasOne(j => j.SourceNode)
            .WithMany()
            .HasForeignKey(j => j.SourceNodeId)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(j => j.TargetNode)
            .WithMany()
            .HasForeignKey(j => j.TargetNodeId)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(j => j.SourceVirtualMachine)
            .WithMany()
            .HasForeignKey(j => j.SourceVirtualMachineId)
            .OnDelete(DeleteBehavior.SetNull);

        e.HasOne(j => j.TargetVirtualMachine)
            .WithMany()
            .HasForeignKey(j => j.TargetVirtualMachineId)
            .OnDelete(DeleteBehavior.SetNull);

        e.HasOne(j => j.TriggeredByUser)
            .WithMany()
            .HasForeignKey(j => j.TriggeredByUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
