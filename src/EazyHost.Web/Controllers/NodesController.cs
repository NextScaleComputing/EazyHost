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

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
public class NodesController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly IProxmoxService _proxmox;
    private readonly IHyperVService _hyperV;
    private readonly IProxmoxBackupService _pbs;
    private readonly IDockerHostService _docker;
    private readonly IVmService _vmService;
    private readonly ISecretProtector _protector;

    public NodesController(
        EazyHostDbContext db,
        IProxmoxService proxmox,
        IHyperVService hyperV,
        IProxmoxBackupService pbs,
        IDockerHostService docker,
        IVmService vmService,
        ISecretProtector protector)
    {
        _db = db;
        _proxmox = proxmox;
        _hyperV = hyperV;
        _pbs = pbs;
        _docker = docker;
        _vmService = vmService;
        _protector = protector;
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
        var clusterId = await _db.ProxmoxNodes
            .Where(n => n.Id == id)
            .Select(n => n.ProxmoxClusterId)
            .FirstOrDefaultAsync();

        if (clusterId.HasValue)
            return Redirect($"/Clusters/{clusterId.Value}/Nodes/{id}");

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

        var dockerOverview = node.HypervisorType == HypervisorType.DockerHost && liveStatus.IsOnline
            ? await _docker.GetOverviewAsync(node)
            : null;

        var vms = node.HypervisorType is HypervisorType.ProxmoxBackupServer or HypervisorType.DockerHost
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

        return View("~/Views/Admin/NodeDetails.cshtml", new AdminNodeDetailsViewModel
        {
            Node = node,
            LiveStatus = liveStatus,
            Vms = vms,
            Backups = backups,
            Docker = dockerOverview,
            TotalIpCount = node.IpAddresses.Count,
            FreeIpCount = node.IpAddresses.Count(ip => ip.VirtualMachineId == null && !ip.IsReserved)
        });
    }

    [HttpPost("/Nodes/{id:guid}/Docker/ContainerAction")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DockerContainerAction(Guid id, string containerId, string action)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.HypervisorType == HypervisorType.DockerHost);
        if (node == null) return NotFound();
        try
        {
            await _docker.ContainerActionAsync(node, containerId, action);
            TempData["Success"] = $"Container action '{action}' completed.";
        }
        catch (Exception ex)
        {
            TempData["Error"] = ex.Message;
        }
        return Redirect(NodeDetailsUrl(node));
    }

    [HttpGet("/Nodes/{id:guid}/Docker/ContainerLogs")]
    public async Task<IActionResult> DockerContainerLogs(Guid id, string containerId, int tail = 200)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.HypervisorType == HypervisorType.DockerHost);
        if (node == null) return NotFound(new { error = "Docker host not found." });
        try
        {
            var logs = await _docker.GetContainerLogsAsync(node, containerId, tail);
            return Json(new { logs });
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("/Nodes/{id:guid}/Docker/PullImage")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DockerPullImage(Guid id, string imageName)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.HypervisorType == HypervisorType.DockerHost);
        if (node == null) return NotFound();
        if (string.IsNullOrWhiteSpace(imageName))
        {
            TempData["Error"] = "Image name is required (e.g. nginx:latest).";
        }
        else
        {
            try
            {
                await _docker.PullImageAsync(node, imageName);
                TempData["Success"] = $"Pulled image '{imageName.Trim()}'.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }
        }
        return Redirect(NodeDetailsUrl(node));
    }

    [HttpPost("/Nodes/{id:guid}/Docker/PruneImages")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DockerPruneImages(Guid id)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.HypervisorType == HypervisorType.DockerHost);
        if (node == null) return NotFound();
        try
        {
            var reclaimed = await _docker.PruneImagesAsync(node);
            var mb = reclaimed / (1024.0 * 1024.0);
            TempData["Success"] = $"Pruned unused Docker images (reclaimed {mb:F1} MB).";
        }
        catch (Exception ex)
        {
            TempData["Error"] = ex.Message;
        }
        return Redirect(NodeDetailsUrl(node));
    }

    [HttpPost("/Nodes/{id:guid}/Docker/RestartStack")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DockerRestartStack(Guid id, string stackName)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.HypervisorType == HypervisorType.DockerHost);
        if (node == null) return NotFound();
        try
        {
            var count = await _docker.RestartStackAsync(node, stackName);
            TempData["Success"] = $"Restarted stack '{stackName}' ({count} container(s)).";
        }
        catch (Exception ex)
        {
            TempData["Error"] = ex.Message;
        }
        return Redirect(NodeDetailsUrl(node));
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
        HypervisorType.DockerHost => _docker.TestConnectionAsync(node),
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
