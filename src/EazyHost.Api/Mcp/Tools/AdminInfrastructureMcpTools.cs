using System.ComponentModel;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace EazyHost.Api.Mcp.Tools;

[McpServerToolType]
public sealed class AdminInfrastructureMcpTools
{
    private readonly EazyHostDbContext _db;
    private readonly IProxmoxService _proxmox;
    private readonly IVmService _vmService;
    private readonly IMcpUserContext _user;

    public AdminInfrastructureMcpTools(
        EazyHostDbContext db,
        IProxmoxService proxmox,
        IVmService vmService,
        IMcpUserContext user)
    {
        _db = db;
        _proxmox = proxmox;
        _vmService = vmService;
        _user = user;
    }

    [McpServerTool(Name = "get_admin_overview", ReadOnly = true, Idempotent = true)]
    [Description("Admin-only summary of platform totals: users, active VMs, active nodes, Docker apps, IP pool utilization, and active provisioning jobs.")]
    public async Task<string> GetAdminOverviewAsync(CancellationToken ct = default)
    {
        _user.RequireAdmin();

        return McpJson.Serialize(new
        {
            totalUsers = await _db.Users.CountAsync(ct),
            activeVms = await _db.VirtualMachines.CountAsync(v => v.Status != VmStatus.Deleted, ct),
            activeDockerApps = await _db.DockerAppInstances.CountAsync(a => a.Status != DockerAppStatus.Deleted, ct),
            activeClusters = await _db.ProxmoxClusters.CountAsync(c => c.IsActive, ct),
            activeNodes = await _db.ProxmoxNodes.CountAsync(n => n.IsActive, ct),
            totalIps = await _db.IpAddresses.CountAsync(ct),
            freeIps = await _db.IpAddresses.CountAsync(ip => ip.VirtualMachineId == null && !ip.IsReserved, ct),
            activeJobs = await _db.ProvisioningJobs.CountAsync(j => j.Status == ProvisioningJobStatus.Queued || j.Status == ProvisioningJobStatus.Running, ct)
        });
    }

    [McpServerTool(Name = "list_clusters", ReadOnly = true, Idempotent = true)]
    [Description("Admin-only list of hypervisor clusters (Proxmox, Hyper-V, Docker Host, PBS) with node and template counts.")]
    public async Task<string> ListClustersAsync(CancellationToken ct = default)
    {
        _user.RequireAdmin();

        var clusters = await _db.ProxmoxClusters
            .AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new
            {
                c.Id,
                c.Name,
                c.Slug,
                HypervisorType = c.HypervisorType.ToString(),
                c.Location,
                c.Description,
                c.IsActive,
                NodeCount = c.Nodes.Count(n => n.IsActive),
                TemplateCount = c.OsTemplates.Count(t => t.IsActive),
                c.CreatedAt
            })
            .ToListAsync(ct);

        return McpJson.Serialize(new { count = clusters.Count, clusters });
    }

    [McpServerTool(Name = "list_nodes", ReadOnly = true, Idempotent = true)]
    [Description("Admin-only list of infrastructure nodes (Proxmox VE, Hyper-V, Docker Hosts, PBS) with VM counts, free IP counts, and latest health metrics.")]
    public async Task<string> ListNodesAsync(
        [Description("Optional cluster GUID filter.")] Guid? clusterId = null,
        [Description("Optional hypervisor type filter: Proxmox, HyperV, ProxmoxBackupServer, or DockerHost.")] string? hypervisorType = null,
        CancellationToken ct = default)
    {
        _user.RequireAdmin();

        var query = _db.ProxmoxNodes
            .AsNoTracking()
            .Include(n => n.ProxmoxCluster)
            .AsQueryable();

        if (clusterId.HasValue)
            query = query.Where(n => n.ProxmoxClusterId == clusterId.Value);

        if (!string.IsNullOrWhiteSpace(hypervisorType))
        {
            if (!Enum.TryParse<HypervisorType>(hypervisorType, ignoreCase: true, out var parsedType))
                throw new McpException($"Invalid hypervisor type '{hypervisorType}'. Valid values: {string.Join(", ", Enum.GetNames<HypervisorType>())}.");
            query = query.Where(n => n.HypervisorType == parsedType);
        }

        var nodes = await query
            .OrderBy(n => n.Name)
            .Select(n => new
            {
                n.Id,
                n.Name,
                ClusterId = n.ProxmoxClusterId,
                ClusterName = n.ProxmoxCluster != null ? n.ProxmoxCluster.Name : null,
                HypervisorType = n.HypervisorType.ToString(),
                n.Host,
                n.Port,
                n.NodeName,
                n.StoragePool,
                n.BridgeName,
                n.IsActive,
                n.LastKnownOnline,
                n.LastCpuUsagePercent,
                n.LastMemoryUsagePercent,
                n.LastStorageUsagePercent,
                n.LastHealthCheckUtc,
                VmCount = n.VirtualMachines.Count(v => v.Status != VmStatus.Deleted),
                DockerAppCount = n.DockerAppInstances.Count(a => a.Status != DockerAppStatus.Deleted),
                FreeIps = n.IpAddresses.Count(ip => ip.VirtualMachineId == null && !ip.IsReserved)
            })
            .ToListAsync(ct);

        return McpJson.Serialize(new { count = nodes.Count, nodes });
    }

    [McpServerTool(Name = "get_node_details", ReadOnly = true, Idempotent = true)]
    [Description("Admin-only live inspection of a node, including live hypervisor connection status, storages, and hosted VMs.")]
    public async Task<string> GetNodeDetailsAsync(
        [Description("The node GUID from list_nodes.")] Guid nodeId,
        CancellationToken ct = default)
    {
        _user.RequireAdmin();

        var node = await _db.ProxmoxNodes
            .AsNoTracking()
            .Include(n => n.ProxmoxCluster)
            .FirstOrDefaultAsync(n => n.Id == nodeId, ct);

        if (node == null)
            throw new McpException($"Node '{nodeId}' was not found.");

        var liveStatus = await _proxmox.TestConnectionAsync(node, ct);
        var vms = await _db.VirtualMachines
            .AsNoTracking()
            .Where(v => v.ProxmoxNodeId == nodeId && v.Status != VmStatus.Deleted)
            .OrderBy(v => v.ProxmoxVmId)
            .Select(v => new
            {
                v.Id,
                v.ProxmoxVmId,
                v.Hostname,
                Status = v.Status.ToString(),
                Owner = v.User.FullName,
                IpAddress = v.AssignedIp != null ? v.AssignedIp.Address : null
            })
            .ToListAsync(ct);

        return McpJson.Serialize(new
        {
            node = new
            {
                node.Id,
                node.Name,
                ClusterName = node.ProxmoxCluster?.Name,
                HypervisorType = node.HypervisorType.ToString(),
                node.Host,
                node.Port,
                node.NodeName,
                node.StoragePool,
                node.BridgeName,
                node.IsActive
            },
            liveStatus,
            vms
        });
    }

    [McpServerTool(Name = "list_ip_groups", ReadOnly = true, Idempotent = true)]
    [Description("Admin-only list of IPAM subnet groups with total, free, assigned, and reserved IP counts.")]
    public async Task<string> ListIpGroupsAsync(
        [Description("Optional cluster GUID filter.")] Guid? clusterId = null,
        CancellationToken ct = default)
    {
        _user.RequireAdmin();

        var query = _db.IpGroups
            .AsNoTracking()
            .Include(g => g.ProxmoxCluster)
            .AsQueryable();

        if (clusterId.HasValue)
            query = query.Where(g => g.ProxmoxClusterId == clusterId.Value);

        var groups = await query
            .OrderBy(g => g.Name)
            .Select(g => new
            {
                g.Id,
                g.Name,
                g.NetworkCidr,
                g.CidrPrefix,
                g.Gateway,
                g.VlanId,
                g.DnsServers,
                g.ProxmoxClusterId,
                ClusterName = g.ProxmoxCluster != null ? g.ProxmoxCluster.Name : null,
                g.IsActive,
                TotalIps = g.IpAddresses.Count,
                FreeIps = g.IpAddresses.Count(ip => ip.VirtualMachineId == null && !ip.IsReserved),
                AssignedIps = g.IpAddresses.Count(ip => ip.VirtualMachineId != null),
                ReservedIps = g.IpAddresses.Count(ip => ip.IsReserved && ip.VirtualMachineId == null)
            })
            .ToListAsync(ct);

        return McpJson.Serialize(new { count = groups.Count, groups });
    }

    [McpServerTool(Name = "import_proxmox_vms", Destructive = false)]
    [Description("Admin-only action that scans Proxmox nodes and imports unmanaged existing VMs into EazyHost.")]
    public async Task<string> ImportProxmoxVmsAsync(
        [Description("Optional cluster GUID to restrict import scope.")] Guid? clusterId = null,
        [Description("Optional node GUID to restrict import scope.")] Guid? nodeId = null,
        CancellationToken ct = default)
    {
        _user.RequireAdmin(writeOperation: true);

        var res = await _vmService.ImportExistingVmsFromProxmoxAsync(_user.UserId, clusterId, nodeId, ct);
        if (!res.Success)
            throw new McpException(res.Error ?? "Failed to import VMs from Proxmox.");

        return McpJson.Serialize(new { imported = res.Data, message = $"Imported {res.Data} VM(s) from Proxmox." });
    }
}
