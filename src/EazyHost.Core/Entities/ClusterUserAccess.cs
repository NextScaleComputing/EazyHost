namespace EazyHost.Core.Entities;

public class ClusterUserAccess
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ProxmoxClusterId { get; set; }
    public ProxmoxCluster ProxmoxCluster { get; set; } = null!;

    public string UserId { get; set; } = string.Empty;
    public ApplicationUser User { get; set; } = null!;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
