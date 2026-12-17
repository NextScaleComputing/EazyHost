using EazyHost.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EazyHost.Infrastructure.Data.Configurations;

public sealed class VirtualMachineConfiguration : IEntityTypeConfiguration<VirtualMachine>
{
    public void Configure(EntityTypeBuilder<VirtualMachine> e)
    {
        e.Property(vm => vm.Hostname).HasMaxLength(128).IsRequired();
        e.Property(vm => vm.ExternalVmId).HasMaxLength(100);
        e.Property(vm => vm.RootUsername).HasMaxLength(64);
        e.Property(vm => vm.EncryptedInitialPassword).HasMaxLength(2000);
        e.Property(vm => vm.LastError).HasMaxLength(1000);

        e.HasOne(vm => vm.User)
            .WithMany(u => u.VirtualMachines)
            .HasForeignKey(vm => vm.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(vm => vm.Project)
            .WithMany(p => p.VirtualMachines)
            .HasForeignKey(vm => vm.ProjectId)
            .OnDelete(DeleteBehavior.SetNull);

        e.HasOne(vm => vm.ProxmoxNode)
            .WithMany(n => n.VirtualMachines)
            .HasForeignKey(vm => vm.ProxmoxNodeId)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(vm => vm.VmPlan)
            .WithMany()
            .HasForeignKey(vm => vm.VmPlanId)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(vm => vm.OsTemplate)
            .WithMany()
            .HasForeignKey(vm => vm.OsTemplateId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class VirtualMachineShareConfiguration : IEntityTypeConfiguration<VirtualMachineShare>
{
    public void Configure(EntityTypeBuilder<VirtualMachineShare> e)
    {
        e.HasIndex(s => new { s.VirtualMachineId, s.SharedWithUserId }).IsUnique();

        e.HasOne(s => s.VirtualMachine)
            .WithMany(vm => vm.Shares)
            .HasForeignKey(s => s.VirtualMachineId)
            .OnDelete(DeleteBehavior.Cascade);

        e.HasOne(s => s.SharedWithUser)
            .WithMany()
            .HasForeignKey(s => s.SharedWithUserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ProvisioningJobConfiguration : IEntityTypeConfiguration<ProvisioningJob>
{
    public void Configure(EntityTypeBuilder<ProvisioningJob> e)
    {
        e.Property(j => j.ProxmoxUpid).HasMaxLength(255);
        e.Property(j => j.ErrorMessage).HasMaxLength(2000);

        e.HasOne(j => j.VirtualMachine)
            .WithMany(vm => vm.ProvisioningJobs)
            .HasForeignKey(j => j.VirtualMachineId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
