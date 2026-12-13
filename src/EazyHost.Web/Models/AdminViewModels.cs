using EazyHost.Core.Entities;

namespace EazyHost.Web.Models;

public class AdminDashboardViewModel
{
    public int TotalUsers { get; set; }
    public int ActiveVms { get; set; }
    public int ActiveNodes { get; set; }
    public int FreeIps { get; set; }
    public int TotalIps { get; set; }
    public int QueuedJobs { get; set; }
    public List<ProvisioningJob> RecentJobs { get; set; } = new();
}

public class AdminIpPoolViewModel
{
    public List<ProxmoxNode> Nodes { get; set; } = new();
    public List<IpAddress> IpAddresses { get; set; } = new();
    public int? SelectedNodeId { get; set; }
}

public class AdminUserRow
{
    public string Id { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public decimal CreditBalance { get; set; }
    public int VmCount { get; set; }
    public DateTime CreatedAt { get; set; }
}
