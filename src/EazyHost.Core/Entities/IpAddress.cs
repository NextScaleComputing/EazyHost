namespace EazyHost.Core.Entities;

public class IpAddress
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Address { get; set; } = string.Empty;
    public int CidrPrefix { get; set; } = 24;
    public string Gateway { get; set; } = string.Empty;
    public Guid? ProxmoxClusterId { get; set; }
    public ProxmoxCluster? ProxmoxCluster { get; set; }

    public Guid? IpGroupId { get; set; }
    public IpGroup? IpGroup { get; set; }

    public Guid? ProxmoxNodeId { get; set; }
    public ProxmoxNode? ProxmoxNode { get; set; }

    public Guid? VirtualMachineId { get; set; }
    public VirtualMachine? VirtualMachine { get; set; }

    public bool IsReserved { get; set; }
    public string? Notes { get; set; }
}
