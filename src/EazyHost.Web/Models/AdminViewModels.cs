using EazyHost.Core.Entities;
using EazyHost.Core.Models;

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
    public string Role { get; set; } = "User";
    public int VmCount { get; set; }
    public bool HasActiveClusterAccess { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class AdminNodeDetailsViewModel
{
    public ProxmoxNode Node { get; set; } = null!;
    public ProxmoxNodeStatus LiveStatus { get; set; } = new();
    public List<VirtualMachine> Vms { get; set; } = new();
    public int FreeIpCount { get; set; }
    public int TotalIpCount { get; set; }
}
