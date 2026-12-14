using System.Security.Claims;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
public class AdminController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly IProxmoxService _proxmox;
    private readonly IHyperVService _hyperV;
    private readonly IProxmoxBackupService _pbs;
    private readonly IDockerHostService _docker;
    private readonly IIpamService _ipam;
    private readonly IVmService _vmService;
    private readonly ITemplateSyncService _templateSync;
    private readonly ISecretProtector _protector;
    private readonly UserManager<ApplicationUser> _userManager;

    public AdminController(
        EazyHostDbContext db,
        IProxmoxService proxmox,
        IHyperVService hyperV,
        IProxmoxBackupService pbs,
        IDockerHostService docker,
        IIpamService ipam,
        IVmService vmService,
        ITemplateSyncService templateSync,
        ISecretProtector protector,
        UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _proxmox = proxmox;
        _hyperV = hyperV;
        _pbs = pbs;
        _docker = docker;
        _ipam = ipam;
        _vmService = vmService;
        _templateSync = templateSync;
        _protector = protector;
        _userManager = userManager;
    }

    // --- UNIFIED DASHBOARD OVERVIEW ---
    [HttpGet("/Dashboard")]
    [HttpGet("/Admin")]
    [HttpGet("/Admin/Index")]
    public async Task<IActionResult> Index()
    {
        var clusters = await _db.ProxmoxClusters
            .Include(c => c.Nodes).ThenInclude(n => n.VirtualMachines)
            .OrderBy(c => c.Id)
            .ToListAsync();

        var vms = clusters.SelectMany(c => c.Nodes).SelectMany(n => n.VirtualMachines)
            .Where(v => v.Status != VmStatus.Deleted)
            .ToList();

        var ipRows = await _db.IpAddresses
            .Select(ip => new { Assigned = ip.VirtualMachineId != null, ip.IsReserved })
            .ToListAsync();

        var model = new AdminDashboardViewModel
        {
            TotalClusters = clusters.Count(c => c.IsActive),
            TotalUsers = await _db.Users.CountAsync(),
            ActiveVms = vms.Count,
            RunningVms = vms.Count(v => v.Status == VmStatus.Running),
            StoppedVms = vms.Count(v => v.Status == VmStatus.Stopped),
            ProxmoxVms = clusters.Where(c => c.HypervisorType == HypervisorType.Proxmox)
                .SelectMany(c => c.Nodes).SelectMany(n => n.VirtualMachines).Count(v => v.Status != VmStatus.Deleted),
            HyperVVms = clusters.Where(c => c.HypervisorType == HypervisorType.HyperV)
                .SelectMany(c => c.Nodes).SelectMany(n => n.VirtualMachines).Count(v => v.Status != VmStatus.Deleted),
            ActiveNodes = clusters.SelectMany(c => c.Nodes).Count(n => n.IsActive),
            TotalStorageNas = await _db.StorageNasAppliances.CountAsync(s => s.IsActive),
            TotalIps = ipRows.Count,
            AssignedIps = ipRows.Count(ip => ip.Assigned),
            ReservedIps = ipRows.Count(ip => !ip.Assigned && ip.IsReserved),
            FreeIps = ipRows.Count(ip => !ip.Assigned && !ip.IsReserved),
            QueuedJobs = await _db.ProvisioningJobs.CountAsync(j =>
                j.Status == ProvisioningJobStatus.Queued || j.Status == ProvisioningJobStatus.Running),
            Clusters = clusters,
            RecentJobs = await _db.ProvisioningJobs
                .Include(j => j.VirtualMachine).ThenInclude(v => v.ProxmoxNode).ThenInclude(n => n.ProxmoxCluster)
                .OrderByDescending(j => j.CreatedAt)
                .Take(15)
                .ToListAsync()
        };
        return View(model);
    }

    // --- CLUSTERS (/Clusters & /Clusters/{id}) ---
    [HttpGet("/Clusters")]
    [HttpGet("/Admin/Clusters")]
    public async Task<IActionResult> Clusters()
    {
        var clusters = await _db.ProxmoxClusters
            .Include(c => c.Nodes).ThenInclude(n => n.VirtualMachines)
            .Include(c => c.OsTemplates)
            .OrderBy(c => c.Id)
            .ToListAsync();
        return View(clusters);
    }

    [HttpGet("/Clusters/{id:guid}")]
    [HttpGet("/Admin/Clusters/{id:guid}")]
    public async Task<IActionResult> ClusterDetails(Guid id)
    {
        var cluster = await _db.ProxmoxClusters.FirstOrDefaultAsync(c => c.Id == id);
        if (cluster == null) return NotFound();

        var nodes = await _db.ProxmoxNodes
            .Include(n => n.VirtualMachines)
            .Include(n => n.IpAddresses)
            .Where(n => n.ProxmoxClusterId == id)
            .OrderBy(n => n.Id)
            .ToListAsync();

        var vms = await _db.VirtualMachines
            .Include(v => v.User)
            .Include(v => v.VmPlan)
            .Include(v => v.OsTemplate)
            .Include(v => v.AssignedIp)
            .Include(v => v.ProxmoxNode)
            .Where(v => v.ProxmoxNode.ProxmoxClusterId == id && v.Status != VmStatus.Deleted)
            .OrderByDescending(v => v.CreatedAt)
            .ToListAsync();

        var templates = await _db.OsTemplates
            .Where(t => t.ProxmoxClusterId == id)
            .OrderBy(t => t.SortOrder)
            .ThenBy(t => t.Id)
            .ToListAsync();

        var storageLinks = await _db.ClusterStorageLinks
            .Include(l => l.StorageNas)
            .Where(l => l.ProxmoxClusterId == id)
            .OrderBy(l => l.Id)
            .ToListAsync();

        var totalIps = await _db.IpAddresses.CountAsync(ip => ip.ProxmoxClusterId == id || (ip.ProxmoxNode != null && ip.ProxmoxNode.ProxmoxClusterId == id));
        var freeIps = await _db.IpAddresses.CountAsync(ip =>
            ip.VirtualMachineId == null && !ip.IsReserved &&
            (ip.ProxmoxClusterId == id || (ip.ProxmoxNode != null && ip.ProxmoxNode.ProxmoxClusterId == id)));

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("Clusters", "/Clusters"),
            new(cluster.Name)
        };

        return View(new AdminClusterDetailsViewModel
        {
            Cluster = cluster,
            Nodes = nodes,
            Vms = vms,
            Templates = templates,
            StorageLinks = storageLinks,
            TotalIpCount = totalIps,
            FreeIpCount = freeIps
        });
    }

    [HttpPost("/Clusters/Create")]
    [HttpPost("/Admin/CreateCluster")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCluster(string name, string slug, HypervisorType hypervisorType, string? location, string? description)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(slug))
        {
            TempData["Error"] = "Cluster Name and Slug are required.";
            return RedirectToAction(nameof(Clusters));
        }

        var normalizedSlug = slug.Trim().ToLowerInvariant();
        if (await _db.ProxmoxClusters.AnyAsync(c => c.Slug == normalizedSlug))
        {
            TempData["Error"] = $"Cluster slug '{normalizedSlug}' already exists.";
            return RedirectToAction(nameof(Clusters));
        }

        var cluster = new ProxmoxCluster
        {
            Name = name.Trim(),
            Slug = normalizedSlug,
            HypervisorType = hypervisorType,
            Location = location?.Trim(),
            Description = description?.Trim(),
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        _db.ProxmoxClusters.Add(cluster);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Created {hypervisorType} cluster '{cluster.Name}'.";
        return RedirectToAction(nameof(ClusterDetails), new { id = cluster.Id });
    }

    [HttpPost("/Clusters/Edit")]
    [HttpPost("/Admin/EditCluster")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditCluster(Guid id, string name, string slug, HypervisorType hypervisorType, string? location, string? description, string? returnUrl = null)
    {
        var cluster = await _db.ProxmoxClusters.FindAsync(id);
        if (cluster == null) return RedirectToAction(nameof(Clusters));

        if (!string.IsNullOrWhiteSpace(name)) cluster.Name = name.Trim();
        if (!string.IsNullOrWhiteSpace(slug))
        {
            var normalizedSlug = slug.Trim().ToLowerInvariant();
            if (await _db.ProxmoxClusters.AnyAsync(c => c.Slug == normalizedSlug && c.Id != id))
            {
                TempData["Error"] = $"Cluster slug '{normalizedSlug}' is already in use.";
                return RedirectToAction(nameof(Clusters));
            }
            cluster.Slug = normalizedSlug;
        }
        cluster.HypervisorType = hypervisorType;
        cluster.Location = location?.Trim();
        cluster.Description = description?.Trim();

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Updated cluster '{cluster.Name}'.";
        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Clusters));
    }

    [HttpPost("/Clusters/Toggle")]
    [HttpPost("/Admin/ToggleCluster")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleCluster(Guid id)
    {
        var cluster = await _db.ProxmoxClusters.FindAsync(id);
        if (cluster != null)
        {
            cluster.IsActive = !cluster.IsActive;
            await _db.SaveChangesAsync();
        }
        return RedirectToAction(nameof(Clusters));
    }

    // --- NODES / HOSTS (/Nodes, /Clusters/{clusterId}/Nodes, /Clusters/{clusterId}/Nodes/{id}) ---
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
        return View(model);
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

        if (node.ProxmoxCluster != null)
        {
            ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
            {
                new("Clusters", "/Clusters"),
                new(node.ProxmoxCluster.Name, $"/Clusters/{node.ProxmoxCluster.Id}"),
                new("Nodes", $"/Clusters/{node.ProxmoxCluster.Id}/Nodes"),
                new(node.Name)
            };
        }
        else
        {
            ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
            {
                new("Nodes & Hosts", "/Nodes"),
                new(node.Name)
            };
        }

        var liveStatus = node.HypervisorType switch
        {
            HypervisorType.HyperV => await _hyperV.TestConnectionAsync(node),
            HypervisorType.ProxmoxBackupServer => await _pbs.TestConnectionAsync(node),
            HypervisorType.DockerHost => await _docker.TestConnectionAsync(node),
            _ => await _proxmox.TestConnectionAsync(node)
        };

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

        return View("NodeDetails", new AdminNodeDetailsViewModel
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
        return Redirect(node.ProxmoxClusterId.HasValue ? $"/Clusters/{node.ProxmoxClusterId.Value}/Nodes/{node.Id}" : $"/Nodes/{node.Id}");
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
        return Redirect(node.ProxmoxClusterId.HasValue ? $"/Clusters/{node.ProxmoxClusterId.Value}/Nodes/{node.Id}" : $"/Nodes/{node.Id}");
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
        return Redirect(node.ProxmoxClusterId.HasValue ? $"/Clusters/{node.ProxmoxClusterId.Value}/Nodes/{node.Id}" : $"/Nodes/{node.Id}");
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
        return Redirect(node.ProxmoxClusterId.HasValue ? $"/Clusters/{node.ProxmoxClusterId.Value}/Nodes/{node.Id}" : $"/Nodes/{node.Id}");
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
            return RedirectToAction(nameof(Clusters));
        }

        if (string.IsNullOrWhiteSpace(node.Name) || string.IsNullOrWhiteSpace(node.Host) || string.IsNullOrWhiteSpace(node.NodeName))
        {
            TempData["Error"] = "Name, Host, and Node Name are required.";
            return RedirectToAction(nameof(Nodes));
        }

        node.ProxmoxClusterId = cluster.Id;
        if (node.HypervisorType is not (HypervisorType.ProxmoxBackupServer or HypervisorType.DockerHost))
            node.HypervisorType = cluster.HypervisorType;
        if (node.HypervisorType == HypervisorType.HyperV && node.Port == 8006)
            node.Port = 8443;
        if (node.HypervisorType == HypervisorType.HyperV &&
            (string.IsNullOrWhiteSpace(node.ApiTokenSecret) || node.ApiTokenSecret.StartsWith("CHANGE-ME", StringComparison.OrdinalIgnoreCase)))
        {
            var keyBytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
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
        if (hypervisorType.HasValue)
            node.HypervisorType = hypervisorType.Value;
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

        var status = node.HypervisorType switch
        {
            HypervisorType.HyperV => await _hyperV.TestConnectionAsync(node),
            HypervisorType.ProxmoxBackupServer => await _pbs.TestConnectionAsync(node),
            HypervisorType.DockerHost => await _docker.TestConnectionAsync(node),
            _ => await _proxmox.TestConnectionAsync(node)
        };
        return Json(status);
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

    // --- UNIFIED IPAM WITH IP GROUPS (/IpPool & /IpPool/{id}) ---
    [HttpGet("/IpPool")]
    [HttpGet("/Admin/IpPool")]
    public async Task<IActionResult> IpPool(Guid? clusterId = null, Guid? nodeId = null)
    {
        if (nodeId.HasValue)
            return Redirect($"/IpPool/All?nodeId={nodeId.Value}");

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem> { new("IP Pool (IPAM)") };

        var groupQuery = _db.IpGroups
            .Include(g => g.ProxmoxCluster)
            .Include(g => g.IpAddresses)
            .AsQueryable();

        if (clusterId.HasValue)
            groupQuery = groupQuery.Where(g => g.ProxmoxClusterId == clusterId.Value || g.ProxmoxClusterId == null);

        var groups = await groupQuery.OrderBy(g => g.NetworkCidr).ThenBy(g => g.Name).ToListAsync();
        var allIpStats = await _db.IpAddresses
            .Select(ip => new { Assigned = ip.VirtualMachineId != null, ip.IsReserved, Ungrouped = ip.IpGroupId == null })
            .ToListAsync();

        var model = new AdminIpGroupsViewModel
        {
            Groups = groups,
            Clusters = await _db.ProxmoxClusters.OrderBy(c => c.Id).ToListAsync(),
            SelectedClusterId = clusterId,
            TotalIps = allIpStats.Count,
            AssignedIps = allIpStats.Count(x => x.Assigned),
            ReservedIps = allIpStats.Count(x => !x.Assigned && x.IsReserved),
            FreeIps = allIpStats.Count(x => !x.Assigned && !x.IsReserved),
            UngroupedCount = allIpStats.Count(x => x.Ungrouped)
        };
        return View(model);
    }

    [HttpGet("/IpPool/{id:guid}")]
    public async Task<IActionResult> IpGroupDetails(Guid id)
    {
        var group = await _db.IpGroups
            .Include(g => g.ProxmoxCluster)
            .FirstOrDefaultAsync(g => g.Id == id);
        if (group == null) return NotFound();

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("IP Pool (IPAM)", "/IpPool"),
            new($"{group.Name} ({group.NetworkCidr})")
        };

        var ips = await _db.IpAddresses
            .Include(ip => ip.IpGroup)
            .Include(ip => ip.ProxmoxCluster)
            .Include(ip => ip.ProxmoxNode)
            .Include(ip => ip.VirtualMachine).ThenInclude(v => v!.ProxmoxNode)
            .Where(ip => ip.IpGroupId == id)
            .OrderBy(ip => ip.Address)
            .ToListAsync();

        return View("IpGroupDetails", new AdminIpGroupDetailsViewModel
        {
            Group = group,
            IpAddresses = ips,
            Clusters = await _db.ProxmoxClusters.OrderBy(c => c.Id).ToListAsync(),
            AssignableVms = await LoadAssignableVmsAsync()
        });
    }

    [HttpGet("/IpPool/All")]
    public async Task<IActionResult> IpPoolAll(Guid? clusterId = null, Guid? nodeId = null)
    {
        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("IP Pool (IPAM)", "/IpPool"),
            new("All IP Addresses")
        };

        var query = _db.IpAddresses
            .Include(ip => ip.IpGroup)
            .Include(ip => ip.ProxmoxCluster)
            .Include(ip => ip.ProxmoxNode)
            .Include(ip => ip.VirtualMachine).ThenInclude(v => v!.ProxmoxNode)
            .AsQueryable();

        if (clusterId.HasValue)
            query = query.Where(ip => ip.ProxmoxClusterId == clusterId.Value || (ip.ProxmoxNode != null && ip.ProxmoxNode.ProxmoxClusterId == clusterId.Value));
        if (nodeId.HasValue)
            query = query.Where(ip => ip.ProxmoxNodeId == nodeId.Value);

        return View("IpGroupDetails", new AdminIpGroupDetailsViewModel
        {
            Group = null,
            IpAddresses = await query.OrderBy(ip => ip.Address).ToListAsync(),
            Clusters = await _db.ProxmoxClusters.OrderBy(c => c.Id).ToListAsync(),
            SelectedClusterId = clusterId,
            SelectedNodeId = nodeId,
            AssignableVms = await LoadAssignableVmsAsync()
        });
    }

    [HttpPost("/IpPool/Groups/Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateIpGroup(string name, string networkCidr, string gateway, int? vlanId, string? dnsServers, Guid? proxmoxClusterId, string? description)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(networkCidr) || string.IsNullOrWhiteSpace(gateway))
        {
            TempData["Error"] = "Group Name, Network CIDR, and Gateway are required.";
            return RedirectToAction(nameof(IpPool));
        }

        var cidrText = networkCidr.Trim();
        var prefix = ParseCidrPrefix(cidrText, 24);
        var group = new IpGroup
        {
            Name = name.Trim(),
            NetworkCidr = cidrText.Contains('/') ? cidrText : $"{cidrText}/{prefix}",
            CidrPrefix = prefix,
            Gateway = gateway.Trim(),
            VlanId = vlanId,
            DnsServers = dnsServers?.Trim(),
            ProxmoxClusterId = proxmoxClusterId,
            Description = description?.Trim(),
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        _db.IpGroups.Add(group);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Created IP group '{group.Name}' ({group.NetworkCidr}).";
        return RedirectToAction(nameof(IpGroupDetails), new { id = group.Id });
    }

    [HttpPost("/IpPool/Groups/Edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditIpGroup(Guid id, string name, string networkCidr, string gateway, int? vlanId, string? dnsServers, Guid? proxmoxClusterId, string? description, string? returnUrl = null)
    {
        var group = await _db.IpGroups.Include(g => g.IpAddresses).FirstOrDefaultAsync(g => g.Id == id);
        if (group == null) return RedirectToAction(nameof(IpPool));

        var cidrText = string.IsNullOrWhiteSpace(networkCidr) ? group.NetworkCidr : networkCidr.Trim();
        var prefix = ParseCidrPrefix(cidrText, group.CidrPrefix);

        if (!string.IsNullOrWhiteSpace(name)) group.Name = name.Trim();
        group.NetworkCidr = cidrText.Contains('/') ? cidrText : $"{cidrText}/{prefix}";
        group.CidrPrefix = prefix;
        if (!string.IsNullOrWhiteSpace(gateway)) group.Gateway = gateway.Trim();
        group.VlanId = vlanId;
        group.DnsServers = dnsServers?.Trim();
        group.ProxmoxClusterId = proxmoxClusterId;
        group.Description = description?.Trim();

        foreach (var ip in group.IpAddresses)
        {
            ip.CidrPrefix = group.CidrPrefix;
            ip.Gateway = group.Gateway;
            ip.ProxmoxClusterId = group.ProxmoxClusterId;
        }

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Updated IP group '{group.Name}'.";
        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(IpPool));
    }

    [HttpPost("/IpPool/Groups/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteIpGroup(Guid id)
    {
        var group = await _db.IpGroups.Include(g => g.IpAddresses).FirstOrDefaultAsync(g => g.Id == id);
        if (group == null) return RedirectToAction(nameof(IpPool));

        if (group.IpAddresses.Any(ip => ip.VirtualMachineId != null))
        {
            TempData["Error"] = $"Cannot delete '{group.Name}' while IPs inside it are assigned to VMs.";
            return RedirectToAction(nameof(IpPool));
        }

        _db.IpAddresses.RemoveRange(group.IpAddresses);
        _db.IpGroups.Remove(group);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Deleted IP group '{group.Name}'.";
        return RedirectToAction(nameof(IpPool));
    }

    [HttpPost("/IpPool/BulkImport")]
    [HttpPost("/Admin/BulkAddIps")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BulkAddIps(Guid? ipGroupId, Guid? proxmoxClusterId, Guid? proxmoxNodeId, string startIp, string endIp, int cidrPrefix, string gateway, string? notes, string? returnUrl = null)
    {
        try
        {
            var added = await _ipam.BulkAddIpRangeAsync(proxmoxNodeId, startIp, endIp, cidrPrefix, gateway, proxmoxClusterId, notes, ipGroupId);
            TempData["Success"] = $"Imported {added} new IPv4 address(es) into pool.";
        }
        catch (Exception ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectIpReturn(returnUrl, ipGroupId);
    }

    [HttpPost("/IpPool/AddSingle")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddSingleIp(Guid ipGroupId, string address, bool isReserved, string? notes, string? returnUrl = null)
    {
        var res = await _ipam.AddSingleIpAsync(ipGroupId, address, isReserved, notes);
        if (res.Success)
            TempData["Success"] = $"Added {res.Data!.Address} to group.";
        else
            TempData["Error"] = res.Error;

        return RedirectIpReturn(returnUrl, ipGroupId);
    }

    [HttpPost("/IpPool/ToggleReserve")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleReserveIp(Guid id, string? returnUrl = null)
    {
        var res = await _ipam.ToggleReserveAsync(id);
        if (res.Success)
            TempData["Success"] = "Updated IP reservation status.";
        else
            TempData["Error"] = res.Error;

        return RedirectIpReturn(returnUrl, null);
    }

    [HttpPost("/IpPool/Assign")]
    [HttpPost("/Admin/AssignIp")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignIp(Guid ipAddressId, Guid virtualMachineId, string? returnUrl = null)
    {
        var res = await _ipam.AssignIpToVmAsync(ipAddressId, virtualMachineId);
        if (res.Success)
            TempData["Success"] = "Assigned IP address to virtual machine.";
        else
            TempData["Error"] = res.Error;

        return RedirectIpReturn(returnUrl, null);
    }

    [HttpPost("/IpPool/Release")]
    [HttpPost("/Admin/ReleaseIp")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReleaseIp(Guid id, string? returnUrl = null)
    {
        await _ipam.ReleaseIpByIdAsync(id);
        TempData["Success"] = "Released IP address back to Available pool.";
        return RedirectIpReturn(returnUrl, null);
    }

    [HttpPost("/IpPool/Delete")]
    [HttpPost("/Admin/DeleteIp")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteIp(Guid id, string? returnUrl = null)
    {
        var ip = await _db.IpAddresses.FindAsync(id);
        if (ip == null) return RedirectIpReturn(returnUrl, null);

        if (ip.VirtualMachineId != null)
        {
            TempData["Error"] = $"Cannot delete {ip.Address} because it is currently assigned to a VM.";
            return RedirectIpReturn(returnUrl, ip.IpGroupId);
        }

        var groupId = ip.IpGroupId;
        _db.IpAddresses.Remove(ip);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Removed {ip.Address} from IPAM pool.";
        return RedirectIpReturn(returnUrl, groupId);
    }

    private Task<List<VirtualMachine>> LoadAssignableVmsAsync() =>
        _db.VirtualMachines
            .Include(v => v.ProxmoxNode).ThenInclude(n => n.ProxmoxCluster)
            .Include(v => v.AssignedIp)
            .Where(v => v.Status != VmStatus.Deleted)
            .OrderBy(v => v.Hostname)
            .ToListAsync();

    private IActionResult RedirectIpReturn(string? returnUrl, Guid? groupId)
    {
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl);
        return groupId.HasValue ? RedirectToAction(nameof(IpGroupDetails), new { id = groupId.Value }) : RedirectToAction(nameof(IpPool));
    }

    private static int ParseCidrPrefix(string cidr, int fallback)
    {
        var parts = cidr.Split('/');
        if (parts.Length == 2 && int.TryParse(parts[1], out var p) && p is >= 8 and <= 32)
            return p;
        return fallback;
    }

    // --- VM SIZE PROFILES (/Plans) ---
    [HttpGet("/Plans")]
    [HttpGet("/Admin/Plans")]
    public async Task<IActionResult> Plans()
    {
        var plans = await _db.VmPlans.OrderBy(p => p.SortOrder).ThenBy(p => p.Id).ToListAsync();
        return View(plans);
    }

    [HttpPost("/Plans/Create")]
    [HttpPost("/Admin/CreatePlan")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreatePlan(VmPlan plan)
    {
        if (string.IsNullOrWhiteSpace(plan.Name) || string.IsNullOrWhiteSpace(plan.Slug))
        {
            TempData["Error"] = "Profile Name and Slug are required.";
            return RedirectToAction(nameof(Plans));
        }

        plan.Slug = plan.Slug.Trim().ToLowerInvariant();
        plan.MonthlyPrice = 0m;
        plan.IsActive = true;
        _db.VmPlans.Add(plan);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Created VM profile '{plan.Name}'.";
        return RedirectToAction(nameof(Plans));
    }

    [HttpPost("/Plans/Edit")]
    [HttpPost("/Admin/EditPlan")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditPlan(Guid id, string name, string slug, int cpuCores, int memoryMb, int diskGb, string? description)
    {
        var plan = await _db.VmPlans.FindAsync(id);
        if (plan == null) return RedirectToAction(nameof(Plans));

        if (!string.IsNullOrWhiteSpace(name)) plan.Name = name.Trim();
        if (!string.IsNullOrWhiteSpace(slug)) plan.Slug = slug.Trim().ToLowerInvariant();
        if (cpuCores > 0) plan.CpuCores = cpuCores;
        if (memoryMb >= 512) plan.MemoryMb = memoryMb;
        if (diskGb >= 10) plan.DiskGb = diskGb;
        plan.Description = description?.Trim() ?? string.Empty;

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Updated VM profile '{plan.Name}'.";
        return RedirectToAction(nameof(Plans));
    }

    [HttpPost("/Plans/Toggle")]
    [HttpPost("/Admin/TogglePlan")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TogglePlan(Guid id)
    {
        var plan = await _db.VmPlans.FindAsync(id);
        if (plan != null)
        {
            plan.IsActive = !plan.IsActive;
            await _db.SaveChangesAsync();
        }
        return RedirectToAction(nameof(Plans));
    }

    // --- OS TEMPLATES (/Templates) ---
    [HttpGet("/Templates")]
    [HttpGet("/Admin/Templates")]
    public async Task<IActionResult> Templates()
    {
        var model = new AdminTemplatesViewModel
        {
            Templates = await _db.OsTemplates
                .Include(t => t.ProxmoxCluster)
                .Include(t => t.NodeReplicas).ThenInclude(r => r.ProxmoxNode)
                .OrderBy(t => t.ProxmoxClusterId)
                .ThenBy(t => t.SortOrder)
                .ThenBy(t => t.Id)
                .ToListAsync(),
            Clusters = await _db.ProxmoxClusters.OrderBy(c => c.Id).ToListAsync(),
            ProxmoxNodes = await _db.ProxmoxNodes
                .Where(n => n.IsActive && n.HypervisorType == HypervisorType.Proxmox)
                .OrderBy(n => n.NodeName)
                .ToListAsync()
        };
        return View(model);
    }

    [HttpPost("/Templates/Sync")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SyncTemplate(Guid id, bool forceReplace = false, CancellationToken ct = default)
    {
        var res = await _templateSync.QueueSyncAsync(id, forceReplace, null, ct);
        if (!res.Success)
            TempData["Error"] = res.Error!;
        else if (res.Data == 0)
            TempData["Success"] = "All Proxmox cluster nodes already have this template synced.";
        else
            TempData["Success"] = $"Queued template {(forceReplace ? "re-sync" : "sync")} to {res.Data} Proxmox node(s).";

        return RedirectToAction(nameof(Templates));
    }

    [HttpPost("/Templates/Create")]
    [HttpPost("/Admin/CreateTemplate")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateTemplate(OsTemplate template, string? returnUrl = null)
    {
        if (string.IsNullOrWhiteSpace(template.Name) || string.IsNullOrWhiteSpace(template.Slug))
        {
            TempData["Error"] = "Template Name and Slug are required.";
            return RedirectToAction(nameof(Templates));
        }

        if (!template.ProxmoxClusterId.HasValue)
            template.ProxmoxClusterId = await _db.ProxmoxClusters.OrderBy(c => c.Id).Select(c => (Guid?)c.Id).FirstOrDefaultAsync();

        template.Slug = template.Slug.Trim().ToLowerInvariant();
        template.IsActive = true;
        _db.OsTemplates.Add(template);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Created OS template '{template.Name}'.";
        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Templates));
    }

    [HttpPost("/Templates/Edit")]
    [HttpPost("/Admin/EditTemplate")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditTemplate(Guid id, Guid? proxmoxClusterId, string name, string slug, int proxmoxTemplateVmId, string? templatePath, string defaultUsername, string? description, string? returnUrl = null)
    {
        var tpl = await _db.OsTemplates.FindAsync(id);
        if (tpl == null) return RedirectToAction(nameof(Templates));

        if (proxmoxClusterId.HasValue) tpl.ProxmoxClusterId = proxmoxClusterId.Value;
        if (!string.IsNullOrWhiteSpace(name)) tpl.Name = name.Trim();
        if (!string.IsNullOrWhiteSpace(slug)) tpl.Slug = slug.Trim().ToLowerInvariant();
        if (proxmoxTemplateVmId > 0) tpl.ProxmoxTemplateVmId = proxmoxTemplateVmId;
        if (templatePath != null) tpl.TemplatePath = templatePath.Trim();
        if (!string.IsNullOrWhiteSpace(defaultUsername)) tpl.DefaultUsername = defaultUsername.Trim();
        tpl.Description = description?.Trim() ?? string.Empty;

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Updated OS template '{tpl.Name}'.";
        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Templates));
    }

    [HttpPost("/Templates/Toggle")]
    [HttpPost("/Admin/ToggleTemplate")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleTemplate(Guid id, string? returnUrl = null)
    {
        var tpl = await _db.OsTemplates.FindAsync(id);
        if (tpl != null)
        {
            tpl.IsActive = !tpl.IsActive;
            await _db.SaveChangesAsync();
        }
        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Templates));
    }

    // --- ENTERPRISE USERS (/Users) ---
    [HttpGet("/Users")]
    [HttpGet("/Admin/Users")]
    public async Task<IActionResult> Users()
    {
        var users = await _db.Users
            .Include(u => u.VirtualMachines)
            .OrderByDescending(u => u.CreatedAt)
            .ToListAsync();

        var rows = new List<AdminUserRow>();
        foreach (var u in users)
        {
            var roles = await _userManager.GetRolesAsync(u);
            var isAdmin = roles.Contains(DbSeeder.AdminRole);
            rows.Add(new AdminUserRow
            {
                Id = u.Id,
                Email = u.Email ?? string.Empty,
                FullName = u.FullName,
                Role = isAdmin ? "Admin" : "User",
                VmCount = u.VirtualMachines.Count(v => v.Status != VmStatus.Deleted),
                CreatedAt = u.CreatedAt
            });
        }

        return View(rows);
    }

    [HttpPost("/Users/Create")]
    [HttpPost("/Admin/CreateUser")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateUser(string fullName, string email, string password, string role)
    {
        if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            TempData["Error"] = "Full name, email, and password are required.";
            return RedirectToAction(nameof(Users));
        }

        var user = new ApplicationUser
        {
            UserName = email.Trim(),
            Email = email.Trim(),
            FullName = fullName.Trim(),
            EmailConfirmed = true
        };

        var result = await _userManager.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            TempData["Error"] = string.Join(" ", result.Errors.Select(e => e.Description));
            return RedirectToAction(nameof(Users));
        }

        var assignedRole = role == DbSeeder.AdminRole ? DbSeeder.AdminRole : DbSeeder.CustomerRole;
        await _userManager.AddToRoleAsync(user, assignedRole);

        TempData["Success"] = $"Created enterprise user '{user.FullName}' ({user.Email}) as {assignedRole}.";
        return RedirectToAction(nameof(Users));
    }

    [HttpPost("/Users/Edit")]
    [HttpPost("/Admin/EditUser")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditUser(string id, string fullName, string email, string role, string? newPassword, string? returnUrl = null)
    {
        var redirect = () => !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? (IActionResult)LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Users));

        var user = await _userManager.FindByIdAsync(id);
        if (user == null) return redirect();

        if (!string.IsNullOrWhiteSpace(fullName)) user.FullName = fullName.Trim();
        if (!string.IsNullOrWhiteSpace(email))
        {
            user.Email = email.Trim();
            user.UserName = email.Trim();
        }

        var updateRes = await _userManager.UpdateAsync(user);
        if (!updateRes.Succeeded)
        {
            TempData["Error"] = string.Join(" ", updateRes.Errors.Select(e => e.Description));
            return redirect();
        }

        var targetRole = role == DbSeeder.AdminRole ? DbSeeder.AdminRole : DbSeeder.CustomerRole;
        var currentRoles = await _userManager.GetRolesAsync(user);
        if (!currentRoles.Contains(targetRole))
        {
            await _userManager.RemoveFromRolesAsync(user, currentRoles);
            await _userManager.AddToRoleAsync(user, targetRole);
        }

        if (!string.IsNullOrWhiteSpace(newPassword))
        {
            var token = await _userManager.GeneratePasswordResetTokenAsync(user);
            var passRes = await _userManager.ResetPasswordAsync(user, token, newPassword);
            if (!passRes.Succeeded)
            {
                TempData["Error"] = string.Join(" ", passRes.Errors.Select(e => e.Description));
                return redirect();
            }
        }

        TempData["Success"] = $"Updated user '{user.FullName}'.";
        return redirect();
    }
}
