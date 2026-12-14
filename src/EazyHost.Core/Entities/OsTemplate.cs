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
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; } = 0;

    public ICollection<OsTemplateNodeReplica> NodeReplicas { get; set; } = new List<OsTemplateNodeReplica>();
}
