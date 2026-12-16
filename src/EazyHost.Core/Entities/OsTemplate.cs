using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

public class OsTemplate
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid? ProxmoxClusterId { get; set; }
    public ProxmoxCluster? ProxmoxCluster { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int ProxmoxTemplateVmId { get; set; }
    public string? TemplatePath { get; set; }
    public string DefaultUsername { get; set; } = "root";
    public string IconKey { get; set; } = "linux";
    public OsFamily OsFamily { get; set; } = OsFamily.Linux;
    public string? OsVersion { get; set; }
    public string? Edition { get; set; }
    public TemplateProvisioningMethod ProvisioningMethod { get; set; } = TemplateProvisioningMethod.CloudInit;
    public int MinCpuCores { get; set; } = 1;
    public int MinMemoryMb { get; set; } = 512;
    public int MinDiskGb { get; set; } = 10;
    public decimal LicenseMonthlyPrice { get; set; } = 0m;
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; } = 0;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<OsTemplateNodeReplica> NodeReplicas { get; set; } = new List<OsTemplateNodeReplica>();
}
