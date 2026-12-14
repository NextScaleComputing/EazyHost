using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

public class Order
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string OrderNumber { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser User { get; set; } = null!;

    public Guid VmPlanId { get; set; }
    public VmPlan VmPlan { get; set; } = null!;

    public Guid? VirtualMachineId { get; set; }
    public VirtualMachine? VirtualMachine { get; set; }

    public decimal Amount { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Paid;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
