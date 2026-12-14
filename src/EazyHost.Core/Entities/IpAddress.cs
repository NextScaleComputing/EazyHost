namespace EazyHost.Core.Entities;

public class IpAddress
{
    public int Id { get; set; }
    public string Address { get; set; } = string.Empty;
    public int CidrPrefix { get; set; } = 24;
    public string Gateway { get; set; } = string.Empty;
    public int? ProxmoxClusterId { get; set; }
    public ProxmoxCluster? ProxmoxCluster { get; set; }

    public int? IpGroupId { get; set; }
    public IpGroup? IpGroup { get; set; }

    public int? ProxmoxNodeId { get; set; }
    public ProxmoxNode? ProxmoxNode { get; set; }

    public int? VirtualMachineId { get; set; }
    public VirtualMachine? VirtualMachine { get; set; }

    public bool IsReserved { get; set; }
    public string? Notes { get; set; }
}
