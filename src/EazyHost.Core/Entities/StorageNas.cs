using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

public class StorageNas
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = string.Empty;
    public NasVendorType Vendor { get; set; } = NasVendorType.TrueNas;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 443;
    public bool UseHttps { get; set; } = true;
    public bool IgnoreSslErrors { get; set; } = true;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? ApiKey { get; set; }
    public string? Location { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<ClusterStorageLink> ClusterLinks { get; set; } = new List<ClusterStorageLink>();
}
