namespace EazyHost.Core.Entities;

public class ClusterUserAccess
{
    public int Id { get; set; }
    public int ProxmoxClusterId { get; set; }
    public ProxmoxCluster ProxmoxCluster { get; set; } = null!;

    public string UserId { get; set; } = string.Empty;
    public ApplicationUser User { get; set; } = null!;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
