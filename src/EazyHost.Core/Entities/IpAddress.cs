namespace EazyHost.Core.Entities;

public class IpAddress
{
    public int Id { get; set; }
    public string Address { get; set; } = string.Empty;
    public int CidrPrefix { get; set; } = 24;
    public string Gateway { get; set; } = string.Empty;
    public int ProxmoxNodeId { get; set; }
    public ProxmoxNode ProxmoxNode { get; set; } = null!;

    public int? VirtualMachineId { get; set; }
    public VirtualMachine? VirtualMachine { get; set; }

    public bool IsReserved { get; set; }
    public string? Notes { get; set; }
}
