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

    // Docker Host / EazyHost.DockerAgent settings
    public string? DockerAgentUrl { get; set; }
    public string DockerStacksPath { get; set; } = "/opt/eazyhost/stacks";
    public int DockerPortRangeStart { get; set; } = 10000;
    public int DockerPortRangeEnd { get; set; } = 19999;
    public DockerReverseProxyType DockerReverseProxy { get; set; } = DockerReverseProxyType.None;
    public string? DockerBaseDomain { get; set; }
    public string? DockerProxyNetwork { get; set; } = "proxy";

    // Proxmox SSH & Cross-Hypervisor Migration settings
    public int SshPort { get; set; } = 22;
    public string? SshUsername { get; set; }
    public string? EncryptedSshPassword { get; set; }
    public string? EncryptedSshPrivateKey { get; set; }
    public string? MigrationStagingPath { get; set; }

    public ICollection<IpAddress> IpAddresses { get; set; } = new List<IpAddress>();
    public ICollection<VirtualMachine> VirtualMachines { get; set; } = new List<VirtualMachine>();
    public ICollection<DockerAppInstance> DockerAppInstances { get; set; } = new List<DockerAppInstance>();
}
