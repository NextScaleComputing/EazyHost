namespace EazyHost.Core.Entities;

public class IpGroup
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = string.Empty;
    public string NetworkCidr { get; set; } = string.Empty;
    public int CidrPrefix { get; set; } = 24;
    public string Gateway { get; set; } = string.Empty;
    public int? VlanId { get; set; }
    public string? DnsServers { get; set; }

    public Guid? ProxmoxClusterId { get; set; }
    public ProxmoxCluster? ProxmoxCluster { get; set; }

    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<IpAddress> IpAddresses { get; set; } = new List<IpAddress>();
}
