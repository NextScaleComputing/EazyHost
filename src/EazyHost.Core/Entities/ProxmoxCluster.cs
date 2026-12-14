using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

public class ProxmoxCluster
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public HypervisorType HypervisorType { get; set; } = HypervisorType.Proxmox;
    public string? Location { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<ProxmoxNode> Nodes { get; set; } = new List<ProxmoxNode>();
    public ICollection<OsTemplate> OsTemplates { get; set; } = new List<OsTemplate>();
    public ICollection<ClusterUserAccess> UserAccesses { get; set; } = new List<ClusterUserAccess>();
    public ICollection<ClusterStorageLink> StorageLinks { get; set; } = new List<ClusterStorageLink>();
}
