using EazyHost.Core.Entities;
using EazyHost.Core.Models;

namespace EazyHost.Web.Models;

public class AdminDashboardViewModel
{
    public int TotalClusters { get; set; }
    public int TotalUsers { get; set; }
    public int ActiveVms { get; set; }
    public int RunningVms { get; set; }
    public int StoppedVms { get; set; }
    public int ProxmoxVms { get; set; }
    public int HyperVVms { get; set; }
    public int ActiveNodes { get; set; }
    public int TotalStorageNas { get; set; }
    public int FreeIps { get; set; }
    public int AssignedIps { get; set; }
    public int ReservedIps { get; set; }
    public int TotalIps { get; set; }
    public int QueuedJobs { get; set; }
    public List<ProxmoxCluster> Clusters { get; set; } = new();
    public List<ProvisioningJob> RecentJobs { get; set; } = new();
    public MonitoringOverviewDto? Monitoring { get; set; }
}

public class AdminClusterDetailsViewModel
{
    public ProxmoxCluster Cluster { get; set; } = null!;
    public List<ProxmoxNode> Nodes { get; set; } = new();
    public List<VirtualMachine> Vms { get; set; } = new();
    public List<OsTemplate> Templates { get; set; } = new();
    public List<ClusterStorageLink> StorageLinks { get; set; } = new();
    public int FreeIpCount { get; set; }
    public int TotalIpCount { get; set; }
}

public class AdminNodesViewModel
{
    public List<ProxmoxNode> Nodes { get; set; } = new();
    public List<ProxmoxCluster> Clusters { get; set; } = new();
    public Guid? SelectedClusterId { get; set; }
    public ProxmoxCluster? SelectedCluster { get; set; }
}

public class AdminTemplatesViewModel
{
    public List<OsTemplate> Templates { get; set; } = new();
    public List<ProxmoxCluster> Clusters { get; set; } = new();
    public List<ProxmoxNode> ProxmoxNodes { get; set; } = new();
}

public class AdminIpGroupsViewModel
{
    public List<IpGroup> Groups { get; set; } = new();
    public List<ProxmoxCluster> Clusters { get; set; } = new();
    public Guid? SelectedClusterId { get; set; }
    public int TotalIps { get; set; }
    public int AssignedIps { get; set; }
    public int FreeIps { get; set; }
    public int ReservedIps { get; set; }
    public int UngroupedCount { get; set; }
}

public class AdminIpGroupDetailsViewModel
{
    public IpGroup? Group { get; set; }
    public List<IpAddress> IpAddresses { get; set; } = new();
    public List<VirtualMachine> AssignableVms { get; set; } = new();
    public List<ProxmoxCluster> Clusters { get; set; } = new();
    public Guid? SelectedClusterId { get; set; }
    public Guid? SelectedNodeId { get; set; }
}

public class AdminIpPoolViewModel
{
    public List<ProxmoxCluster> Clusters { get; set; } = new();
    public List<ProxmoxNode> Nodes { get; set; } = new();
    public List<IpAddress> IpAddresses { get; set; } = new();
    public List<VirtualMachine> AssignableVms { get; set; } = new();
    public Guid? SelectedClusterId { get; set; }
    public Guid? SelectedNodeId { get; set; }
}

public class AdminUserRow
{
    public string Id { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Role { get; set; } = "User";
    public int VmCount { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class UserDetailsViewModel
{
    public ApplicationUser User { get; set; } = null!;
    public string Role { get; set; } = "User";
    public bool CanEdit { get; set; }
    public bool IsSelf { get; set; }
    public List<VirtualMachine> OwnedVms { get; set; } = new();
    public List<VirtualMachineShare> SharedVms { get; set; } = new();
    public List<ProjectMember> ProjectMemberships { get; set; } = new();
    public List<SystemLog> RecentActivity { get; set; } = new();
}

public class AdminNodeDetailsViewModel
{
    public ProxmoxNode Node { get; set; } = null!;
    public ProxmoxNodeStatus LiveStatus { get; set; } = new();
    public List<VirtualMachine> Vms { get; set; } = new();
    public Dictionary<Guid, ProxmoxClusterVmInfo> LiveSpecs { get; set; } = new();
    public List<PbsBackupSnapshot> Backups { get; set; } = new();
    public DockerHostOverview? Docker { get; set; }
    public DockerAgentHostStatus? AgentStatus { get; set; }
    public List<DockerAgentStackInfo> AgentStacks { get; set; } = new();
    public int FreeIpCount { get; set; }
    public int TotalIpCount { get; set; }
}

public class VmDockerViewModel
{
    public VmDetailsViewModel VmDetails { get; set; } = null!;
    public ProxmoxNode? DockerHostNode { get; set; }
    public AdminNodeDetailsViewModel? DockerHostModel { get; set; }
    public DockerAgentHostStatus? AgentStatus { get; set; }
    public List<DockerAgentStackInfo> AgentStacks { get; set; } = new();
}

public class AdminStorageDetailsViewModel
{
    public StorageNas Nas { get; set; } = null!;
    public NasTelemetryStatus Telemetry { get; set; } = new();
    public List<ProxmoxCluster> Clusters { get; set; } = new();
    public List<ClusterStorageLink> ClusterLinks { get; set; } = new();
}
