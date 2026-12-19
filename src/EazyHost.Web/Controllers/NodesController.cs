using System.Security.Claims;
using System.Security.Cryptography;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
public class NodesController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly IProxmoxService _proxmox;
    private readonly IHyperVService _hyperV;
    private readonly IProxmoxBackupService _pbs;
    private readonly IVmService _vmService;
    private readonly ISecretProtector _protector;
    private readonly IMemoryCache _cache;
    private static readonly TimeSpan LiveSpecsCacheTtl = TimeSpan.FromMinutes(5);

    public NodesController(
        EazyHostDbContext db,
        IProxmoxService proxmox,
        IHyperVService hyperV,
        IProxmoxBackupService pbs,
        IVmService vmService,
        ISecretProtector protector,
        IMemoryCache cache)
    {
        _db = db;
        _proxmox = proxmox;
        _hyperV = hyperV;
        _pbs = pbs;
        _vmService = vmService;
        _protector = protector;
        _cache = cache;
    }

    [HttpGet("/Nodes")]
    [HttpGet("/Admin/Nodes")]
    [HttpGet("/Clusters/{clusterId:guid}/Nodes")]
    public async Task<IActionResult> Nodes(Guid? clusterId = null)
    {
        var clusters = await _db.ProxmoxClusters.OrderBy(c => c.Id).ToListAsync();
        ProxmoxCluster? selectedCluster = null;

        var query = _db.ProxmoxNodes
            .Include(n => n.ProxmoxCluster)
            .Include(n => n.VirtualMachines)
            .Include(n => n.IpAddresses)
            .Where(n => n.HypervisorType != HypervisorType.DockerHost)
            .AsQueryable();

        if (clusterId.HasValue)
        {
            selectedCluster = clusters.FirstOrDefault(c => c.Id == clusterId.Value);
            if (selectedCluster == null) return NotFound();
            query = query.Where(n => n.ProxmoxClusterId == clusterId.Value);

            ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
            {
                new("Clusters", "/Clusters"),
                new(selectedCluster.Name, $"/Clusters/{selectedCluster.Id}"),
                new("Nodes")
            };
        }
        else
        {
            ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
            {
                new("Nodes & Hosts")
            };
        }

        var model = new AdminNodesViewModel
        {
            Nodes = await query.OrderBy(n => n.ProxmoxClusterId).ThenBy(n => n.Id).ToListAsync(),
            Clusters = clusters,
            SelectedClusterId = clusterId,
            SelectedCluster = selectedCluster
        };
        return View("~/Views/Admin/Nodes.cshtml", model);
    }

    [HttpGet("/Nodes/{id:guid}")]
    [HttpGet("/Admin/NodeDetails/{id:guid}")]
    public async Task<IActionResult> NodeDetailsLegacy(Guid id)
    {
        var nodeInfo = await _db.ProxmoxNodes
            .Where(n => n.Id == id)
            .Select(n => new { n.ProxmoxClusterId, n.HypervisorType })
            .FirstOrDefaultAsync();

        if (nodeInfo?.HypervisorType == HypervisorType.DockerHost)
            return Redirect($"/DockerHosts/{id}");

        if (nodeInfo?.ProxmoxClusterId.HasValue == true)
            return Redirect($"/Clusters/{nodeInfo.ProxmoxClusterId.Value}/Nodes/{id}");

        return await NodeDetails(Guid.Empty, id);
    }

    [HttpGet("/Clusters/{clusterId:guid}/Nodes/{id:guid}")]
    public async Task<IActionResult> NodeDetails(Guid clusterId, Guid id)
    {
        var node = await _db.ProxmoxNodes
            .Include(n => n.ProxmoxCluster)
            .Include(n => n.IpAddresses)
            .FirstOrDefaultAsync(n => n.Id == id && (clusterId == Guid.Empty || n.ProxmoxClusterId == clusterId));
        if (node == null) return NotFound();
        if (node.HypervisorType == HypervisorType.DockerHost)
            return Redirect($"/DockerHosts/{node.Id}");

        ViewData["Breadcrumbs"] = node.ProxmoxCluster != null
            ? new List<BreadcrumbItem>
            {
                new("Clusters", "/Clusters"),
                new(node.ProxmoxCluster.Name, $"/Clusters/{node.ProxmoxCluster.Id}"),
                new("Nodes", $"/Clusters/{node.ProxmoxCluster.Id}/Nodes"),
                new(node.Name)
            }
            : new List<BreadcrumbItem>
            {
                new("Nodes & Hosts", "/Nodes"),
                new(node.Name)
            };

        var liveStatus = await ProbeNodeAsync(node);

        var backups = node.HypervisorType == HypervisorType.ProxmoxBackupServer && liveStatus.IsOnline
            ? await _pbs.GetBackupsAsync(node)
            : new List<PbsBackupSnapshot>();

        var vms = node.HypervisorType == HypervisorType.ProxmoxBackupServer
            ? new List<VirtualMachine>()
            : await _db.VirtualMachines
                .Include(v => v.User)
                .Include(v => v.VmPlan)
                .Include(v => v.OsTemplate)
                .Include(v => v.AssignedIp)
                .Include(v => v.Shares)
                .Where(v => v.ProxmoxNodeId == id && v.Status != VmStatus.Deleted)
                .OrderBy(v => v.ProxmoxVmId)
                .ThenBy(v => v.Hostname)
                .ToListAsync();

        var liveSpecs = liveStatus.IsOnline && node.HypervisorType != HypervisorType.ProxmoxBackupServer && vms.Count > 0
            ? await LoadNodeVmLiveSpecsAsync(node, vms)
            : new Dictionary<Guid, ProxmoxClusterVmInfo>();

        return View("~/Views/Admin/NodeDetails.cshtml", new AdminNodeDetailsViewModel
        {
            Node = node,
            LiveStatus = liveStatus,
            Vms = vms,
            LiveSpecs = liveSpecs,
            Backups = backups,
            TotalIpCount = node.IpAddresses.Count,
            FreeIpCount = node.IpAddresses.Count(ip => ip.VirtualMachineId == null && !ip.IsReserved)
        });
    }

    private async Task<Dictionary<Guid, ProxmoxClusterVmInfo>> LoadNodeVmLiveSpecsAsync(ProxmoxNode node, List<VirtualMachine> vms)
    {
        var cacheKey = node.HypervisorType == HypervisorType.HyperV
            ? $"vm-live-specs:hv-node:{node.Id}"
            : (node.ProxmoxClusterId.HasValue ? $"vm-live-specs:cluster:{node.ProxmoxClusterId.Value}" : $"vm-live-specs:node:{node.Id}");

        if (!_cache.TryGetValue<List<ProxmoxClusterVmInfo>>(cacheKey, out var items) || items == null)
        {
            try
            {
                items = node.HypervisorType == HypervisorType.HyperV
                    ? await _hyperV.ListClusterVmsAsync(node)
                    : await _proxmox.ListClusterVmsAsync(node);
                _cache.Set(cacheKey, items, LiveSpecsCacheTtl);
            }
            catch
            {
                return new Dictionary<Guid, ProxmoxClusterVmInfo>();
            }
        }

        var result = new Dictionary<Guid, ProxmoxClusterVmInfo>();
        var byVmId = items.Where(x => x.VmId > 0).GroupBy(x => x.VmId).ToDictionary(x => x.Key, x => x.First());
        var byExtId = items.Where(x => !string.IsNullOrWhiteSpace(x.ExternalVmId))
            .GroupBy(x => x.ExternalVmId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var vm in vms)
        {
            if (node.HypervisorType == HypervisorType.HyperV && !string.IsNullOrWhiteSpace(vm.ExternalVmId) &&
                byExtId.TryGetValue(vm.ExternalVmId, out var hvInfo))
                result[vm.Id] = hvInfo;
            else if (vm.ProxmoxVmId.HasValue && byVmId.TryGetValue(vm.ProxmoxVmId.Value, out var pveInfo))
                result[vm.Id] = pveInfo;
        }

        return result;
    }

    [HttpGet("/Nodes/{id:guid}/DiskSmart")]
    public async Task<IActionResult> DiskSmart(Guid id, string disk)
    {
        if (string.IsNullOrWhiteSpace(disk) || !disk.StartsWith("/dev/", StringComparison.Ordinal))
            return BadRequest(new { error = "Invalid disk device path." });

        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id);
        if (node == null || node.HypervisorType != HypervisorType.Proxmox)
            return NotFound(new { error = "Proxmox node not found." });

        try
        {
            var smart = await _proxmox.GetDiskSmartAsync(node, disk);
            return Json(smart);
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("/Nodes/Add")]
    [HttpPost("/Admin/AddNode")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddNode(ProxmoxNode node, string? sshPassword = null, string? sshPrivateKey = null, string? returnUrl = null)
    {
        var cluster = node.ProxmoxClusterId.HasValue
            ? await _db.ProxmoxClusters.FindAsync(node.ProxmoxClusterId.Value)
            : await _db.ProxmoxClusters.OrderBy(c => c.Id).FirstOrDefaultAsync();

        if (cluster == null)
        {
            TempData["Error"] = "Create a cluster first before adding a host/node.";
            return Redirect("/Clusters");
        }

        if (node.HypervisorType == HypervisorType.DockerHost)
        {
            TempData["Error"] = "Please add Docker hosts from the Docker Hosts page.";
            return Redirect("/DockerHosts");
        }

        if (string.IsNullOrWhiteSpace(node.Name) || string.IsNullOrWhiteSpace(node.Host) || string.IsNullOrWhiteSpace(node.NodeName))
        {
            TempData["Error"] = "Name, Host, and Node Name are required.";
            return RedirectToAction(nameof(Nodes));
        }

        ApplyNewNodeDefaults(node, cluster, sshPassword, sshPrivateKey);
        _db.ProxmoxNodes.Add(node);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Added {node.HypervisorType} host '{node.Name}' to cluster '{cluster.Name}'.";
        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Nodes));
    }

    [HttpPost("/Nodes/Edit")]
    [HttpPost("/Admin/EditNode")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditNode(
        Guid id, Guid? proxmoxClusterId, HypervisorType? hypervisorType, string name, string host, int port, string nodeName,
        string storagePool, string bridgeName, string? username, string? password, string? apiTokenId, string? apiTokenSecret,
        string? dockerAgentUrl = null, string? dockerStacksPath = null, int? dockerPortRangeStart = null, int? dockerPortRangeEnd = null,
        DockerReverseProxyType? dockerReverseProxy = null, string? dockerBaseDomain = null, string? dockerProxyNetwork = null,
        int? sshPort = null, string? sshUsername = null, string? sshPassword = null, string? sshPrivateKey = null, string? migrationStagingPath = null,
        string? returnUrl = null)
    {
        var node = await _db.ProxmoxNodes.FindAsync(id);
        if (node == null) return RedirectToAction(nameof(Nodes));

        if (hypervisorType == HypervisorType.DockerHost)
        {
            TempData["Error"] = "Please manage Docker hosts from the Docker Hosts page.";
            return Redirect("/DockerHosts");
        }

        if (proxmoxClusterId.HasValue)
        {
            var targetCluster = await _db.ProxmoxClusters.FindAsync(proxmoxClusterId.Value);
            if (targetCluster != null)
            {
                node.ProxmoxClusterId = targetCluster.Id;
                if (!hypervisorType.HasValue && node.HypervisorType is not (HypervisorType.ProxmoxBackupServer or HypervisorType.DockerHost))
                    node.HypervisorType = targetCluster.HypervisorType;
            }
        }
        if (hypervisorType.HasValue) node.HypervisorType = hypervisorType.Value;
        if (!string.IsNullOrWhiteSpace(name)) node.Name = name.Trim();
        if (!string.IsNullOrWhiteSpace(host)) node.Host = host.Trim();
        if (port > 0) node.Port = port;
        if (!string.IsNullOrWhiteSpace(nodeName)) node.NodeName = nodeName.Trim();
        if (!string.IsNullOrWhiteSpace(storagePool)) node.StoragePool = storagePool.Trim();
        if (!string.IsNullOrWhiteSpace(bridgeName)) node.BridgeName = bridgeName.Trim();
        if (!string.IsNullOrWhiteSpace(username)) node.Username = username.Trim();
        if (!string.IsNullOrWhiteSpace(password)) node.Password = password;
        if (!string.IsNullOrWhiteSpace(apiTokenId)) node.ApiTokenId = apiTokenId.Trim();
        if (!string.IsNullOrWhiteSpace(apiTokenSecret)) node.ApiTokenSecret = apiTokenSecret.Trim();
        if (dockerAgentUrl != null) node.DockerAgentUrl = string.IsNullOrWhiteSpace(dockerAgentUrl) ? null : dockerAgentUrl.Trim();
        if (!string.IsNullOrWhiteSpace(dockerStacksPath)) node.DockerStacksPath = dockerStacksPath.Trim();
        if (dockerPortRangeStart is > 1024) node.DockerPortRangeStart = dockerPortRangeStart.Value;
        if (dockerPortRangeEnd is > 1024) node.DockerPortRangeEnd = dockerPortRangeEnd.Value;
        if (dockerReverseProxy.HasValue) node.DockerReverseProxy = dockerReverseProxy.Value;
        if (dockerBaseDomain != null) node.DockerBaseDomain = string.IsNullOrWhiteSpace(dockerBaseDomain) ? null : dockerBaseDomain.Trim();
        if (dockerProxyNetwork != null) node.DockerProxyNetwork = string.IsNullOrWhiteSpace(dockerProxyNetwork) ? null : dockerProxyNetwork.Trim();
        if (sshPort is > 0 and <= 65535) node.SshPort = sshPort.Value;
        if (sshUsername != null) node.SshUsername = string.IsNullOrWhiteSpace(sshUsername) ? null : sshUsername.Trim();
        if (!string.IsNullOrWhiteSpace(sshPassword)) node.EncryptedSshPassword = _protector.Protect(sshPassword);
        if (!string.IsNullOrWhiteSpace(sshPrivateKey)) node.EncryptedSshPrivateKey = _protector.Protect(sshPrivateKey.Trim());
        if (migrationStagingPath != null) node.MigrationStagingPath = string.IsNullOrWhiteSpace(migrationStagingPath) ? null : migrationStagingPath.Trim();

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Updated node '{node.Name}'.";
        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Nodes));
    }

    [HttpPost("/Nodes/Toggle")]
    [HttpPost("/Admin/ToggleNode")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleNode(Guid id, string? returnUrl = null)
    {
        var node = await _db.ProxmoxNodes.FindAsync(id);
        if (node != null)
        {
            node.IsActive = !node.IsActive;
            await _db.SaveChangesAsync();
        }
        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Nodes));
    }

    [HttpGet("/Nodes/{id:guid}/Test")]
    [HttpGet("/Admin/TestNode/{id:guid}")]
    public async Task<IActionResult> TestNode(Guid id)
    {
        var node = await _db.ProxmoxNodes.FindAsync(id);
        if (node == null) return NotFound(new { isOnline = false, errorMessage = "Node not found." });
        return Json(await ProbeNodeAsync(node));
    }

    [HttpPost("/Clusters/SyncVms")]
    [HttpPost("/Admin/ImportProxmoxVms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ImportProxmoxVms(Guid? clusterId = null, Guid? nodeId = null, string? returnUrl = null)
    {
        var adminUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var res = await _vmService.ImportExistingVmsFromProxmoxAsync(adminUserId, clusterId, nodeId);
        if (res.Success)
            TempData["Success"] = nodeId.HasValue
                ? $"Synced this node and imported {res.Data} new VM(s)."
                : (clusterId.HasValue
                    ? $"Synced cluster and imported {res.Data} new VM(s)."
                    : $"Synced all clusters and imported {res.Data} new VM(s).");
        else
            TempData["Error"] = res.Error;

        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Nodes));
    }

    private Task<ProxmoxNodeStatus> ProbeNodeAsync(ProxmoxNode node) => node.HypervisorType switch
    {
        HypervisorType.HyperV => _hyperV.TestConnectionAsync(node),
        HypervisorType.ProxmoxBackupServer => _pbs.TestConnectionAsync(node),
        _ => _proxmox.TestConnectionAsync(node)
    };

    private static string NodeDetailsUrl(ProxmoxNode node) =>
        node.ProxmoxClusterId.HasValue ? $"/Clusters/{node.ProxmoxClusterId.Value}/Nodes/{node.Id}" : $"/Nodes/{node.Id}";

    private void ApplyNewNodeDefaults(ProxmoxNode node, ProxmoxCluster cluster, string? sshPassword, string? sshPrivateKey)
    {
        node.ProxmoxClusterId = cluster.Id;
        if (node.HypervisorType is not (HypervisorType.ProxmoxBackupServer or HypervisorType.DockerHost))
            node.HypervisorType = cluster.HypervisorType;
        if (node.HypervisorType == HypervisorType.HyperV && node.Port == 8006)
            node.Port = 8443;
        if (node.HypervisorType == HypervisorType.HyperV &&
            (string.IsNullOrWhiteSpace(node.ApiTokenSecret) || node.ApiTokenSecret.StartsWith("CHANGE-ME", StringComparison.OrdinalIgnoreCase)))
        {
            var keyBytes = RandomNumberGenerator.GetBytes(32);
            node.ApiTokenSecret = Convert.ToBase64String(keyBytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        }
        else if (node.HypervisorType == HypervisorType.ProxmoxBackupServer && (node.Port == 8006 || node.Port <= 0))
            node.Port = 8007;
        else if (node.HypervisorType == HypervisorType.DockerHost && (node.Port == 8006 || node.Port <= 0))
            node.Port = string.IsNullOrWhiteSpace(node.ApiTokenSecret) ? 2375 : 9443;

        if (node.SshPort <= 0) node.SshPort = 22;
        if (!string.IsNullOrWhiteSpace(node.SshUsername)) node.SshUsername = node.SshUsername.Trim();
        if (!string.IsNullOrWhiteSpace(node.MigrationStagingPath)) node.MigrationStagingPath = node.MigrationStagingPath.Trim();
        if (!string.IsNullOrWhiteSpace(sshPassword)) node.EncryptedSshPassword = _protector.Protect(sshPassword);
        if (!string.IsNullOrWhiteSpace(sshPrivateKey)) node.EncryptedSshPrivateKey = _protector.Protect(sshPrivateKey.Trim());
        node.CreatedAt = DateTime.UtcNow;
        node.IsActive = true;
    }
}
