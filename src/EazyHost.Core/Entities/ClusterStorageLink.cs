using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

public class ClusterStorageLink
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid StorageNasId { get; set; }
    public StorageNas StorageNas { get; set; } = null!;
    public Guid ProxmoxClusterId { get; set; }
    public ProxmoxCluster ProxmoxCluster { get; set; } = null!;
    public string StorageName { get; set; } = string.Empty;
    public StorageProtocol Protocol { get; set; } = StorageProtocol.Nfs;
    public string ExportPath { get; set; } = string.Empty;
    public string ContentTypes { get; set; } = "images,iso,vztmpl,backup";
    public string? ShareUsername { get; set; }
    public string? SharePassword { get; set; }
    public bool IsMountedOnHypervisor { get; set; }
    public DateTime? LastAttachedAt { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
