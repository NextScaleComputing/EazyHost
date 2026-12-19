using EazyHost.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EazyHost.Infrastructure.Data.Configurations;

public sealed class ProjectVmSuffixConfiguration : IEntityTypeConfiguration<ProjectVmSuffix>
{
    public void Configure(EntityTypeBuilder<ProjectVmSuffix> e)
    {
        e.ToTable("ProjectVmSuffixes");
        e.Property(x => x.Suffix).HasMaxLength(200).IsRequired();
        e.HasIndex(x => new { x.ProjectId, x.Suffix }).IsUnique();

        e.HasOne(x => x.Project)
            .WithMany(p => p.VmSuffixes)
            .HasForeignKey(x => x.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class VmNoteConfiguration : IEntityTypeConfiguration<VmNote>
{
    public void Configure(EntityTypeBuilder<VmNote> e)
    {
        e.ToTable("VmNotes");
        e.Property(x => x.ActionType).HasMaxLength(64).IsRequired();
        e.Property(x => x.Content).HasMaxLength(4000).IsRequired();
        e.Property(x => x.CreatedByName).HasMaxLength(200).IsRequired();
        e.Property(x => x.UpdatedByName).HasMaxLength(200);
        e.HasIndex(x => new { x.VirtualMachineId, x.NoteDateUtc });

        e.HasOne(x => x.VirtualMachine)
            .WithMany(vm => vm.Notes)
            .HasForeignKey(x => x.VirtualMachineId)
            .OnDelete(DeleteBehavior.Cascade);

        e.HasOne(x => x.CreatedByUser)
            .WithMany()
            .HasForeignKey(x => x.CreatedByUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
