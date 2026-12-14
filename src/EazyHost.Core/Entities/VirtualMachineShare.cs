using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

public class VirtualMachineShare
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid VirtualMachineId { get; set; }
    public VirtualMachine VirtualMachine { get; set; } = null!;

    public string SharedWithUserId { get; set; } = string.Empty;
    public ApplicationUser SharedWithUser { get; set; } = null!;

    public VmSharePermission Permission { get; set; } = VmSharePermission.Operator;
    public DateTime SharedAt { get; set; } = DateTime.UtcNow;
}
