using EazyHost.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EazyHost.Infrastructure.Data.Configurations;

public sealed class IpGroupConfiguration : IEntityTypeConfiguration<IpGroup>
{
    public void Configure(EntityTypeBuilder<IpGroup> e)
    {
        e.ToTable("IpGroups");
        e.Property(g => g.Name).HasMaxLength(120).IsRequired();
        e.Property(g => g.NetworkCidr).HasMaxLength(64).IsRequired();
        e.Property(g => g.Gateway).HasMaxLength(45).IsRequired();
        e.Property(g => g.DnsServers).HasMaxLength(200);
        e.Property(g => g.Description).HasMaxLength(500);

        e.HasOne(g => g.ProxmoxCluster)
            .WithMany()
            .HasForeignKey(g => g.ProxmoxClusterId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class IpAddressConfiguration : IEntityTypeConfiguration<IpAddress>
{
    public void Configure(EntityTypeBuilder<IpAddress> e)
    {
        e.Property(ip => ip.Address).HasMaxLength(45).IsRequired();
        e.Property(ip => ip.Gateway).HasMaxLength(45).IsRequired();
        e.HasIndex(ip => ip.Address).IsUnique();

        e.HasOne(ip => ip.IpGroup)
            .WithMany(g => g.IpAddresses)
            .HasForeignKey(ip => ip.IpGroupId)
            .OnDelete(DeleteBehavior.SetNull);

        e.HasOne(ip => ip.ProxmoxCluster)
            .WithMany()
            .HasForeignKey(ip => ip.ProxmoxClusterId)
            .OnDelete(DeleteBehavior.SetNull);

        e.HasOne(ip => ip.ProxmoxNode)
            .WithMany(n => n.IpAddresses)
            .HasForeignKey(ip => ip.ProxmoxNodeId)
            .OnDelete(DeleteBehavior.SetNull);

        e.HasOne(ip => ip.VirtualMachine)
            .WithOne(vm => vm.AssignedIp)
            .HasForeignKey<IpAddress>(ip => ip.VirtualMachineId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
