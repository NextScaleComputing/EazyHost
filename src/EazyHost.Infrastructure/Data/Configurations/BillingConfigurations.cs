using EazyHost.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EazyHost.Infrastructure.Data.Configurations;

public sealed class WalletTransactionConfiguration : IEntityTypeConfiguration<WalletTransaction>
{
    public void Configure(EntityTypeBuilder<WalletTransaction> e)
    {
        e.Property(t => t.Amount).HasPrecision(18, 2);
        e.Property(t => t.BalanceAfter).HasPrecision(18, 2);
        e.Property(t => t.Description).HasMaxLength(255);

        e.HasOne(t => t.User)
            .WithMany(u => u.WalletTransactions)
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> e)
    {
        e.Property(o => o.OrderNumber).HasMaxLength(50).IsRequired();
        e.HasIndex(o => o.OrderNumber).IsUnique();
        e.Property(o => o.Amount).HasPrecision(18, 2);

        e.HasOne(o => o.User)
            .WithMany(u => u.Orders)
            .HasForeignKey(o => o.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(o => o.VmPlan)
            .WithMany()
            .HasForeignKey(o => o.VmPlanId)
            .OnDelete(DeleteBehavior.Restrict);

        e.HasOne(o => o.VirtualMachine)
            .WithMany()
            .HasForeignKey(o => o.VirtualMachineId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
