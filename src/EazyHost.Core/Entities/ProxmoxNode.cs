using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

public class ProxmoxNode
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid? ProxmoxClusterId { get; set; }
    public ProxmoxCluster? ProxmoxCluster { get; set; }
    public HypervisorType HypervisorType { get; set; } = HypervisorType.Proxmox;
    public string Name { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 8006;
    public string NodeName { get; set; } = "pve";
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? ApiTokenId { get; set; }
    public string? ApiTokenSecret { get; set; }
    public string StoragePool { get; set; } = "local-lvm";
    public string BridgeName { get; set; } = "vmbr0";
    public int VmIdStart { get; set; } = 200;
    public int VmIdEnd { get; set; } = 999;
    public bool IgnoreSslErrors { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<IpAddress> IpAddresses { get; set; } = new List<IpAddress>();
    public ICollection<VirtualMachine> VirtualMachines { get; set; } = new List<VirtualMachine>();
}
