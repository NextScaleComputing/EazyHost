using System.Net.WebSockets;
using System.Security.Claims;
using System.Text.Json;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using EazyHost.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace EazyHost.Web.Controllers;

[Authorize]
public class VmController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly IVmService _vmService;
    private readonly IIpamService _ipam;
    private readonly IWalletService _wallet;
    private readonly IProxmoxService _proxmox;
    private readonly IHyperVService _hyperV;
    private readonly IDockerHostService _docker;
    private readonly IDockerAgentService _dockerAgent;
    private readonly IVmScriptService _vmScripts;
    private readonly GuacamoleProxyService _guac;
    private readonly IVmPdfExportService _pdfExport;
    private readonly IMemoryCache _cache;
    private readonly ILogger<VmController> _logger;
    private static readonly TimeSpan LiveSpecsCacheTtl = TimeSpan.FromMinutes(5);

    public VmController(EazyHostDbContext db, IVmService vmService, IIpamService ipam, IWalletService wallet, IProxmoxService proxmox, IHyperVService hyperV, IDockerHostService docker, IDockerAgentService dockerAgent, IVmScriptService vmScripts, GuacamoleProxyService guac, IVmPdfExportService pdfExport, IMemoryCache cache, ILogger<VmController> logger)
    {
        _db = db;
        _vmService = vmService;
        _ipam = ipam;
        _wallet = wallet;
        _proxmox = proxmox;
        _hyperV = hyperV;
        _docker = docker;
        _dockerAgent = dockerAgent;
        _vmScripts = vmScripts;
        _guac = guac;
        _pdfExport = pdfExport;
        _cache = cache;
        _logger = logger;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private bool IsAdmin => User.IsInRole(DbSeeder.AdminRole);

    [HttpGet("/Vms")]
    [HttpGet("/Vm")]
    [HttpGet("/Vm/Index")]
    public async Task<IActionResult> Index(bool refresh = false)
    {
        var ownedVms = await _db.VirtualMachines
            .Include(v => v.VmPlan)
            .Include(v => v.OsTemplate)
            .Include(v => v.AssignedIp)
            .Include(v => v.Project).ThenInclude(p => p!.Members)
            .Include(v => v.Project).ThenInclude(p => p!.VirtualMachines)
            .Include(v => v.ProxmoxNode).ThenInclude(n => n.ProxmoxCluster)
            .Include(v => v.Shares)
            .Where(v => v.Status != VmStatus.Deleted &&
                        (IsAdmin || v.UserId == UserId || (v.ProjectId != null && v.Project!.Members.Any(m => m.UserId == UserId))))
            .OrderByDescending(v => v.CreatedAt)
            .ToListAsync();

        var ownedIds = ownedVms.Select(v => v.Id).ToHashSet();

        var sharedWithMe = IsAdmin
            ? new List<EazyHost.Core.Entities.VirtualMachineShare>()
            : await _db.VirtualMachineShares
                .Include(s => s.VirtualMachine).ThenInclude(v => v.User)
                .Include(s => s.VirtualMachine).ThenInclude(v => v.VmPlan)
                .Include(s => s.VirtualMachine).ThenInclude(v => v.OsTemplate)
                .Include(s => s.VirtualMachine).ThenInclude(v => v.AssignedIp)
                .Include(s => s.VirtualMachine).ThenInclude(v => v.Project)
                .Include(s => s.VirtualMachine).ThenInclude(v => v.ProxmoxNode).ThenInclude(n => n.ProxmoxCluster)
                .Where(s => s.SharedWithUserId == UserId && s.VirtualMachine.Status != VmStatus.Deleted && !ownedIds.Contains(s.VirtualMachineId))
                .OrderByDescending(s => s.SharedAt)
                .ToListAsync();

        var clusters = await _db.ProxmoxClusters
            .Where(c => c.IsActive)
            .OrderBy(c => c.Id)
            .ToListAsync();

        var projects = await _db.Projects
            .Where(p => p.IsActive && (IsAdmin || p.Members.Any(m => m.UserId == UserId)))
            .OrderBy(p => p.Name)
            .ToListAsync();

        var allVms = ownedVms.Concat(sharedWithMe.Select(s => s.VirtualMachine)).ToList();
        var (liveSpecs, syncedAt) = await LoadLiveSpecsAsync(allVms, refresh);

        return View(new VmListViewModel
        {
            OwnedVms = ownedVms,
            SharedWithMe = sharedWithMe,
            Clusters = clusters,
            Projects = projects,
            LiveSpecs = liveSpecs,
            LiveSpecsSyncedAtUtc = syncedAt
        });
    }

    private sealed record CachedClusterVmSpecs(List<ProxmoxClusterVmInfo> Items, DateTime SyncedAtUtc);

    private static string ClusterSpecsCacheKey(HypervisorType type, Guid? clusterId, Guid fallbackNodeId) =>
        type == HypervisorType.HyperV
            ? $"vm-live-specs:hv-node:{fallbackNodeId}"
            : (clusterId.HasValue ? $"vm-live-specs:cluster:{clusterId.Value}" : $"vm-live-specs:node:{fallbackNodeId}");

    private async Task<(Dictionary<Guid, ProxmoxClusterVmInfo> Specs, DateTime? SyncedAtUtc)> LoadLiveSpecsAsync(
        List<EazyHost.Core.Entities.VirtualMachine> vms, bool forceRefresh)
    {
        var result = new Dictionary<Guid, ProxmoxClusterVmInfo>();
        if (!vms.Any()) return (result, null);

        var groups = vms
            .Where(v => v.ProxmoxNode != null &&
                        v.ProxmoxNode.HypervisorType != HypervisorType.ProxmoxBackupServer &&
                        v.ProxmoxNode.HypervisorType != HypervisorType.DockerHost)
            .GroupBy(v => ClusterSpecsCacheKey(v.ProxmoxNode.HypervisorType, v.ProxmoxNode.ProxmoxClusterId, v.ProxmoxNodeId))
            .ToList();

        var fetchTasks = groups.Select(g => FetchClusterGroupSpecsAsync(g.Key, g.First().ProxmoxNode, forceRefresh)).ToList();
        var fetched = await Task.WhenAll(fetchTasks);

        DateTime? oldestSync = null;
        for (var i = 0; i < groups.Count; i++)
        {
            var entry = fetched[i];
            if (entry == null) continue;
            if (oldestSync == null || entry.SyncedAtUtc < oldestSync) oldestSync = entry.SyncedAtUtc;

            var byVmId = entry.Items.Where(x => x.VmId > 0).GroupBy(x => x.VmId).ToDictionary(x => x.Key, x => x.First());
            var byExtId = entry.Items.Where(x => !string.IsNullOrWhiteSpace(x.ExternalVmId))
                .GroupBy(x => x.ExternalVmId!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);

            foreach (var vm in groups[i])
            {
                if (vm.ProxmoxNode.HypervisorType == HypervisorType.HyperV && !string.IsNullOrWhiteSpace(vm.ExternalVmId) &&
                    byExtId.TryGetValue(vm.ExternalVmId, out var hvInfo))
                    result[vm.Id] = hvInfo;
                else if (vm.ProxmoxVmId.HasValue && byVmId.TryGetValue(vm.ProxmoxVmId.Value, out var pveInfo))
                    result[vm.Id] = pveInfo;
            }
        }

        return (result, oldestSync);
    }

    private async Task<CachedClusterVmSpecs?> FetchClusterGroupSpecsAsync(string cacheKey, EazyHost.Core.Entities.ProxmoxNode seedNode, bool forceRefresh)
    {
        if (!forceRefresh && _cache.TryGetValue<CachedClusterVmSpecs>(cacheKey, out var cached) && cached != null)
            return cached;

        try
        {
            var items = seedNode.HypervisorType == HypervisorType.HyperV
                ? await _hyperV.ListClusterVmsAsync(seedNode)
                : await _proxmox.ListClusterVmsAsync(seedNode);

            var entry = new CachedClusterVmSpecs(items, DateTime.UtcNow);
            _cache.Set(cacheKey, entry, LiveSpecsCacheTtl);
            return entry;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not fetch live VM specs for {CacheKey}", cacheKey);
            return _cache.TryGetValue<CachedClusterVmSpecs>(cacheKey, out var stale) ? stale : null;
        }
    }

    private async Task InvalidateVmSpecsCacheAsync(Guid vmId)
    {
        var node = await _db.VirtualMachines
            .Where(v => v.Id == vmId)
            .Select(v => new { v.ProxmoxNode.HypervisorType, v.ProxmoxNodeId, v.ProxmoxNode.ProxmoxClusterId })
            .FirstOrDefaultAsync();
        if (node != null)
            _cache.Remove(ClusterSpecsCacheKey(node.HypervisorType, node.ProxmoxClusterId, node.ProxmoxNodeId));
    }

    [HttpGet("/Vms/Deploy")]
    [HttpGet("/Vm/Deploy")]
    public async Task<IActionResult> Deploy(Guid? planId = null, Guid? clusterId = null, Guid? projectId = null)
    {
        var clusters = await _db.ProxmoxClusters
            .Include(c => c.Nodes.Where(n => n.IsActive && n.HypervisorType == HypervisorType.Proxmox))
            .Where(c => c.IsActive && c.HypervisorType == HypervisorType.Proxmox)
            .OrderBy(c => c.Id)
            .ToListAsync();

        var proxmoxClusterIds = clusters.Select(c => c.Id).ToHashSet();
        var selectedClusterId = clusterId.HasValue && proxmoxClusterIds.Contains(clusterId.Value)
            ? clusterId.Value
            : clusters.FirstOrDefault()?.Id ?? Guid.Empty;
        var plans = await _db.VmPlans.Where(p => p.IsActive).OrderBy(p => p.SortOrder).ToListAsync();
        var templates = await _db.OsTemplates
            .Where(t => t.IsActive && t.ProxmoxClusterId != null && proxmoxClusterIds.Contains(t.ProxmoxClusterId.Value))
            .OrderBy(t => t.SortOrder)
            .ToListAsync();
        var writableProjects = await GetWritableProjectsAsync();
        var ipGroups = await _db.IpGroups
            .Include(g => g.IpAddresses)
            .Include(g => g.ProxmoxCluster)
            .Where(g => g.IsActive && (g.ProxmoxClusterId == null || proxmoxClusterIds.Contains(g.ProxmoxClusterId.Value)))
            .OrderBy(g => g.Name)
            .ToListAsync();

        var initialTemplate = templates.FirstOrDefault(t => t.ProxmoxClusterId == selectedClusterId) ?? templates.FirstOrDefault();

        var model = new VmDeployViewModel
        {
            ClusterId = selectedClusterId,
            ProjectId = projectId.HasValue && writableProjects.Any(p => p.Id == projectId.Value) ? projectId : null,
            VmPlanId = planId ?? plans.FirstOrDefault(p => p.IsPopular)?.Id ?? plans.FirstOrDefault()?.Id ?? Guid.Empty,
            OsTemplateId = initialTemplate?.Id ?? Guid.Empty,
            Hostname = $"vm-{Random.Shared.Next(1000, 9999)}.eazyhost.local",
            RootUsername = initialTemplate?.DefaultUsername ?? "ubuntu",
            UserBalance = await _wallet.GetBalanceAsync(UserId),
            Clusters = clusters,
            Projects = writableProjects,
            IpGroups = ipGroups,
            Plans = plans,
            Templates = templates
        };

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("Virtual Machines", "/Vms"),
            new("Deploy VM")
        };

        return View(model);
    }

    [HttpPost("/Vms/Deploy")]
    [HttpPost("/Vm/Deploy")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deploy(VmDeployViewModel model)
    {
        if (!ModelState.IsValid)
        {
            await PopulateDeployListsAsync(model);
            return View(model);
        }

        Guid? validatedProjectId = null;
        if (model.ProjectId.HasValue)
        {
            var canDeployInProject = IsAdmin || await _db.ProjectMembers.AnyAsync(m =>
                m.ProjectId == model.ProjectId.Value && m.UserId == UserId && m.Role >= ProjectRole.Operator);
            if (!canDeployInProject)
            {
                ModelState.AddModelError(string.Empty, "You need Operator, Admin, or Owner permission to deploy into that project.");
                await PopulateDeployListsAsync(model);
                return View(model);
            }
            validatedProjectId = model.ProjectId;
        }

        var effectiveHostname = model.Hostname.Trim();
        if (validatedProjectId.HasValue)
        {
            var projectSuffixes = await _db.ProjectVmSuffixes
                .Where(s => s.ProjectId == validatedProjectId.Value)
                .Select(s => s.Suffix)
                .ToListAsync();

            if (projectSuffixes.Count > 0)
            {
                var chosenSuffix = projectSuffixes.FirstOrDefault(s =>
                    s.Equals((model.HostnameSuffix ?? string.Empty).Trim().TrimStart('.').TrimEnd('.'), StringComparison.OrdinalIgnoreCase));
                if (chosenSuffix == null)
                {
                    ModelState.AddModelError(nameof(model.HostnameSuffix), "Please select a hostname suffix from the selected project.");
                    await PopulateDeployListsAsync(model);
                    return View(model);
                }

                effectiveHostname = ComposeHostnameWithSuffix(effectiveHostname, chosenSuffix, projectSuffixes);
            }
        }

        var result = await _vmService.DeployVmAsync(UserId, new VmDeployRequest
        {
            ClusterId = model.ClusterId,
            ProxmoxNodeId = model.ProxmoxNodeId,
            ProjectId = validatedProjectId,
            IpGroupId = model.IpGroupId,
            IpAddressId = model.IpAddressId,
            VmPlanId = model.VmPlanId,
            OsTemplateId = model.OsTemplateId,
            Hostname = effectiveHostname,
            Notes = model.Notes,
            RootUsername = model.RootUsername,
            RootPassword = model.RootPassword,
            SshPublicKey = model.SshPublicKey
        });

        if (!result.Success)
        {
            ModelState.AddModelError(string.Empty, result.Error!);
            await PopulateDeployListsAsync(model);
            return View(model);
        }

        TempData["Success"] = $"Provisioning started for {result.Data!.Hostname}! Your VM will be ready shortly.";
        return RedirectToAction(nameof(Details), new { id = result.Data.Id });
    }

    private async Task PopulateDeployListsAsync(VmDeployViewModel model)
    {
        model.Clusters = await _db.ProxmoxClusters
            .Include(c => c.Nodes.Where(n => n.IsActive && n.HypervisorType == HypervisorType.Proxmox))
            .Where(c => c.IsActive && c.HypervisorType == HypervisorType.Proxmox)
            .OrderBy(c => c.Id)
            .ToListAsync();
        var proxmoxClusterIds = model.Clusters.Select(c => c.Id).ToHashSet();
        model.Plans = await _db.VmPlans.Where(p => p.IsActive).OrderBy(p => p.SortOrder).ToListAsync();
        model.Templates = await _db.OsTemplates
            .Where(t => t.IsActive && t.ProxmoxClusterId != null && proxmoxClusterIds.Contains(t.ProxmoxClusterId.Value))
            .OrderBy(t => t.SortOrder)
            .ToListAsync();
        model.Projects = await GetWritableProjectsAsync();
        model.IpGroups = await _db.IpGroups
            .Include(g => g.IpAddresses)
            .Include(g => g.ProxmoxCluster)
            .Where(g => g.IsActive && (g.ProxmoxClusterId == null || proxmoxClusterIds.Contains(g.ProxmoxClusterId.Value)))
            .OrderBy(g => g.Name)
            .ToListAsync();
        model.UserBalance = await _wallet.GetBalanceAsync(UserId);
    }

    private Task<List<EazyHost.Core.Entities.Project>> GetWritableProjectsAsync() =>
        _db.Projects
            .Include(p => p.VmSuffixes)
            .Where(p => p.IsActive && (IsAdmin || p.Members.Any(m => m.UserId == UserId && m.Role >= ProjectRole.Operator)))
            .OrderBy(p => p.Name)
            .ToListAsync();

    private static string ComposeHostnameWithSuffix(string rawName, string suffix, IEnumerable<string> knownSuffixes)
    {
        var name = rawName.Trim().TrimEnd('.');
        var cleanSuffix = suffix.Trim().TrimStart('.').TrimEnd('.').ToLowerInvariant();
        if (name.EndsWith("." + cleanSuffix, StringComparison.OrdinalIgnoreCase))
            name = name[..^(cleanSuffix.Length + 1)];
        else
        {
            foreach (var s in knownSuffixes.OrderByDescending(x => x.Length))
            {
                if (name.EndsWith("." + s, StringComparison.OrdinalIgnoreCase))
                {
                    name = name[..^(s.Length + 1)];
                    break;
                }
            }
        }
        return $"{name}.{cleanSuffix}";
    }

    [HttpGet("/Vms/{id:guid}")]
    [HttpGet("/Vm/Details/{id:guid}")]
    public async Task<IActionResult> Details(Guid id)
    {
        var vm = await _db.VirtualMachines
            .Include(v => v.User)
            .Include(v => v.VmPlan)
            .Include(v => v.OsTemplate)
            .Include(v => v.AssignedIp)
            .Include(v => v.Project).ThenInclude(p => p!.Members)
            .Include(v => v.Project).ThenInclude(p => p!.VirtualMachines)
            .Include(v => v.ProxmoxNode).ThenInclude(n => n.ProxmoxCluster)
            .Include(v => v.Shares).ThenInclude(s => s.SharedWithUser)
            .FirstOrDefaultAsync(v => v.Id == id && (
                IsAdmin || v.UserId == UserId ||
                v.Shares.Any(s => s.SharedWithUserId == UserId) ||
                (v.ProjectId != null && v.Project!.Members.Any(m => m.UserId == UserId))));

        if (vm == null) return NotFound();

        var myProjectRole = vm.Project?.Members.FirstOrDefault(m => m.UserId == UserId)?.Role;
        var isOwnerOrAdmin = IsAdmin || vm.UserId == UserId || myProjectRole is ProjectRole.Owner or ProjectRole.Admin;
        var myShare = vm.Shares.FirstOrDefault(s => s.SharedWithUserId == UserId);

        var assignableProjects = isOwnerOrAdmin
            ? await _db.Projects
                .Where(p => p.IsActive && (IsAdmin || p.Members.Any(m => m.UserId == UserId && m.Role >= ProjectRole.Admin)))
                .OrderBy(p => p.Name)
                .ToListAsync()
            : new List<EazyHost.Core.Entities.Project>();

        ProxmoxVmHardwareConfig? hardwareConfig = null;
        string? hardwareError = null;
        var snapshots = new List<ProxmoxVmSnapshotInfo>();
        var backups = new List<ProxmoxVmBackupInfo>();
        var backupStorages = new List<ProxmoxBackupStorageInfo>();
        string? snapshotBackupError = null;

        if (vm.ProxmoxNode.HypervisorType == HypervisorType.Proxmox && vm.ProxmoxVmId.HasValue &&
            vm.Status is not (VmStatus.Pending or VmStatus.Provisioning or VmStatus.Deleting or VmStatus.Deleted))
        {
            var hwTask = SafeFetchAsync(() => _proxmox.GetVmHardwareConfigAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value),
                ex => { _logger.LogWarning(ex, "Could not load live Proxmox hardware config for VM {VmId}", vm.Id); hardwareError = ex.Message; });
            var snapTask = SafeFetchAsync(() => _proxmox.ListSnapshotsAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value),
                ex => { _logger.LogWarning(ex, "Could not load snapshots for VM {VmId}", vm.Id); snapshotBackupError ??= ex.Message; });
            var storTask = SafeFetchAsync(() => _proxmox.ListBackupStoragesAsync(vm.ProxmoxNode),
                ex => { _logger.LogWarning(ex, "Could not load backup storages for VM {VmId}", vm.Id); });
            var bakTask = SafeFetchAsync(() => _proxmox.ListVmBackupsAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value),
                ex => { _logger.LogWarning(ex, "Could not load backups for VM {VmId}", vm.Id); snapshotBackupError ??= ex.Message; });

            await Task.WhenAll(hwTask, snapTask, storTask, bakTask);
            hardwareConfig = hwTask.Result;
            snapshots = snapTask.Result ?? new List<ProxmoxVmSnapshotInfo>();
            backupStorages = storTask.Result ?? new List<ProxmoxBackupStorageInfo>();
            backups = bakTask.Result ?? new List<ProxmoxVmBackupInfo>();
        }

        var model = new VmDetailsViewModel
        {
            Vm = vm,
            IsOwnerOrAdmin = isOwnerOrAdmin,
            MySharePermission = myShare?.Permission,
            MyProjectRole = myProjectRole,
            AssignableProjects = assignableProjects,
            Shares = vm.Shares.OrderBy(s => s.SharedAt).ToList(),
            Templates = await _db.OsTemplates
                .Where(t => t.IsActive && t.ProxmoxClusterId == vm.ProxmoxNode.ProxmoxClusterId)
                .OrderBy(t => t.SortOrder)
                .ToListAsync(),
            Plans = await _db.VmPlans
                .Where(p => p.IsActive)
                .OrderBy(p => p.SortOrder)
                .ToListAsync(),
            RecentJobs = await _db.ProvisioningJobs
                .Where(j => j.VirtualMachineId == vm.Id)
                .OrderByDescending(j => j.CreatedAt)
                .Take(10)
                .ToListAsync(),
            HardwareConfig = hardwareConfig,
            HardwareError = hardwareError,
            Snapshots = snapshots,
            Backups = backups,
            BackupStorages = backupStorages,
            SnapshotBackupError = snapshotBackupError,
            ProvisioningScripts = await _vmScripts.GetScriptsAsync(activeOnly: true),
            ScriptExecutions = await _vmScripts.GetExecutionsAsync(vm.Id),
            Notes = await _db.VmNotes
                .Where(n => n.VirtualMachineId == vm.Id)
                .OrderByDescending(n => n.NoteDateUtc)
                .ThenByDescending(n => n.CreatedAtUtc)
                .ToListAsync(),
            ProjectSuffixes = vm.ProjectId.HasValue
                ? await _db.ProjectVmSuffixes
                    .Where(s => s.ProjectId == vm.ProjectId.Value)
                    .OrderByDescending(s => s.IsDefault)
                    .ThenBy(s => s.Suffix)
                    .ToListAsync()
                : new List<EazyHost.Core.Entities.ProjectVmSuffix>(),
            ProxmoxTargetNodes = vm.ProxmoxNode.HypervisorType == HypervisorType.HyperV
                ? await _db.ProxmoxNodes
                    .Include(n => n.ProxmoxCluster)
                    .Where(n => n.IsActive && n.HypervisorType == HypervisorType.Proxmox)
                    .OrderBy(n => n.Name)
                    .ToListAsync()
                : new List<EazyHost.Core.Entities.ProxmoxNode>(),
            MigrationJobs = vm.ProxmoxNode.HypervisorType == HypervisorType.HyperV
                ? await LoadVmMigrationJobsSafeAsync(vm.Id)
                : new List<EazyHost.Core.Entities.VmMigrationJob>()
        };

        ViewData["Breadcrumbs"] = vm.Project != null
            ? new List<BreadcrumbItem>
            {
                new("Projects", "/Projects"),
                new(vm.Project.Name, $"/Projects/{vm.Project.Id}"),
                new(vm.Hostname)
            }
            : new List<BreadcrumbItem>
            {
                new("Virtual Machines", "/Vms"),
                new(vm.Hostname)
            };

        return View(model);
    }

    [HttpPost("/Vms/{id:guid}/ExportPdf")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ExportPdf(Guid id, [FromForm] VmPdfExportRequest request)
    {
        var vm = await LoadVmForPdfAsync(id);
        if (vm == null) return NotFound();

        ProxmoxVmHardwareConfig? hardwareConfig = null;
        if (vm.ProxmoxNode.HypervisorType == HypervisorType.Proxmox && vm.ProxmoxVmId.HasValue &&
            vm.Status is not (VmStatus.Pending or VmStatus.Provisioning or VmStatus.Deleting or VmStatus.Deleted))
        {
            hardwareConfig = await SafeFetchAsync(
                () => _proxmox.GetVmHardwareConfigAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value),
                ex => _logger.LogWarning(ex, "Could not load live Proxmox hardware config for PDF export of VM {VmId}", vm.Id));
        }

        if (string.IsNullOrWhiteSpace(request.Password) && request.UseStoredPassword)
        {
            var secretRes = await _vmService.RevealInitialPasswordAsync(UserId, id, IsAdmin);
            if (secretRes.Success) request.Password = secretRes.Data;
        }

        var nowUtc = DateTime.UtcNow;
        var consoleUrl = $"{Request.Scheme}://{Request.Host}/Vms/{vm.Id}/Console";
        var isWindows = EazyHost.Infrastructure.Services.VmScriptService.IsWindowsTemplate(vm.OsTemplate?.Name);
        var pdfBytes = _pdfExport.GenerateVmInfoPdf(new VmPdfDocumentContext(vm, hardwareConfig, request, consoleUrl, isWindows, nowUtc));
        var fileName = _pdfExport.BuildFileName(vm.Hostname, nowUtc);

        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        return File(pdfBytes, "application/pdf", fileName);
    }

    [HttpPost("/Vms/{id:guid}/Secret/Reveal")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RevealSecret(Guid id, CancellationToken ct)
    {
        var res = await _vmService.RevealInitialPasswordAsync(UserId, id, IsAdmin, ct);
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        if (!res.Success) return BadRequest(new { error = res.Error });
        return Json(new { password = res.Data });
    }

    [HttpPost("/Vms/{id:guid}/Secret/Remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveSecret(Guid id, CancellationToken ct)
    {
        var res = await _vmService.RemoveInitialPasswordAsync(UserId, id, IsAdmin, ct);
        TempData[res.Success ? "Success" : "Error"] = res.Success
            ? "Stored initial password permanently removed from EazyHost."
            : res.Error;
        return RedirectToAction(nameof(Details), new { id });
    }

    private Task<EazyHost.Core.Entities.VirtualMachine?> LoadVmForPdfAsync(Guid id) =>
        _db.VirtualMachines
            .AsNoTracking()
            .Include(v => v.User)
            .Include(v => v.VmPlan)
            .Include(v => v.OsTemplate)
            .Include(v => v.AssignedIp).ThenInclude(ip => ip!.IpGroup)
            .Include(v => v.Project).ThenInclude(p => p!.Members)
            .Include(v => v.ProxmoxNode).ThenInclude(n => n.ProxmoxCluster)
            .Include(v => v.Shares)
            .FirstOrDefaultAsync(v => v.Id == id && (
                IsAdmin || v.UserId == UserId ||
                v.Shares.Any(s => s.SharedWithUserId == UserId) ||
                (v.ProjectId != null && v.Project!.Members.Any(m => m.UserId == UserId))));

    [HttpPost("/Vms/{id:guid}/Scripts/Run")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RunScript(
        Guid id,
        Guid scriptId,
        string? sshUsername,
        int sshPort,
        string? sshPassword,
        string? sshPrivateKey,
        string? sshPrivateKeyPassphrase,
        string? variablesJson,
        CancellationToken ct)
    {
        Dictionary<string, string>? vars = null;
        if (!string.IsNullOrWhiteSpace(variablesJson))
        {
            try { vars = JsonSerializer.Deserialize<Dictionary<string, string>>(variablesJson); } catch { }
        }

        var result = await _vmScripts.QueueOnDemandExecutionAsync(UserId, id, new RunVmScriptRequest
        {
            ScriptId = scriptId,
            SshUsername = sshUsername,
            SshPort = sshPort <= 0 ? 22 : sshPort,
            SshPassword = sshPassword,
            SshPrivateKey = sshPrivateKey,
            SshPrivateKeyPassphrase = sshPrivateKeyPassphrase,
            Variables = vars
        }, IsAdmin, ct);

        TempData[result.Success ? "Success" : "Error"] = result.Success
            ? $"Queued '{result.Data!.ScriptNameSnapshot}' on this VM."
            : result.Error!;

        return Redirect($"/Vms/{id}?tab=scripts");
    }

    [HttpGet("/Vms/{id:guid}/Scripts/Executions")]
    public async Task<IActionResult> ScriptExecutions(Guid id, CancellationToken ct)
    {
        var hasAccess = await _db.VirtualMachines.AnyAsync(v => v.Id == id && (
            IsAdmin || v.UserId == UserId ||
            v.Shares.Any(s => s.SharedWithUserId == UserId) ||
            (v.ProjectId != null && v.Project!.Members.Any(m => m.UserId == UserId))), ct);
        if (!hasAccess) return Forbid();

        var executions = await _vmScripts.GetExecutionsAsync(id, 30, ct);
        return Json(executions.Select(e => new
        {
            id = e.Id,
            scriptId = e.ScriptId,
            scriptName = e.ScriptNameSnapshot,
            detectedDistro = e.DetectedDistro,
            triggerSource = e.TriggerSource.ToString(),
            status = e.Status.ToString(),
            targetHost = e.TargetHost,
            sshPort = e.SshPort,
            sshUsername = e.SshUsername,
            variablesJson = e.VariablesJson,
            outputLog = e.OutputLog ?? "",
            exitCode = e.ExitCode,
            errorMessage = e.ErrorMessage,
            createdAt = e.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss"),
            startedAt = e.StartedAt?.ToString("yyyy-MM-dd HH:mm:ss"),
            completedAt = e.CompletedAt?.ToString("yyyy-MM-dd HH:mm:ss")
        }));
    }

    [HttpPost("/Vms/SetProject")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetProject(Guid id, Guid? projectId)
    {
        var vm = await _db.VirtualMachines
            .Include(v => v.Project).ThenInclude(p => p!.Members)
            .Include(v => v.Project).ThenInclude(p => p!.VirtualMachines)
            .FirstOrDefaultAsync(v => v.Id == id);
        if (vm == null) return NotFound();

        var curRole = vm.Project?.Members.FirstOrDefault(m => m.UserId == UserId)?.Role;
        if (!IsAdmin && vm.UserId != UserId && curRole is not (ProjectRole.Owner or ProjectRole.Admin))
            return Forbid();

        if (projectId.HasValue)
        {
            var canAssignTarget = IsAdmin || await _db.ProjectMembers.AnyAsync(m =>
                m.ProjectId == projectId.Value && m.UserId == UserId && m.Role >= ProjectRole.Admin);
            if (!canAssignTarget)
            {
                TempData["Error"] = "You need Project Admin or Owner role on the target project.";
                return RedirectToAction(nameof(Details), new { id });
            }
        }

        vm.ProjectId = projectId;
        vm.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await AddVmNoteAsync(id, "SetProject", projectId.HasValue ? $"Assigned VM to project ({projectId.Value})." : "Removed VM from project.");

        TempData["Success"] = projectId.HasValue ? "Updated VM project tag." : "Removed VM from project.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("/Vms/SetIpAddress")]
    [Authorize(Roles = DbSeeder.AdminRole)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetIpAddress(Guid id, string ipAddress, string? gateway = null, int? cidrPrefix = null)
    {
        var vm = await _db.VirtualMachines.FirstOrDefaultAsync(v => v.Id == id);
        if (vm == null) return NotFound();

        var res = await _ipam.AssignOrCreateIpAsync(id, ipAddress, gateway, cidrPrefix);
        if (!res.Success)
        {
            TempData["Error"] = res.Error;
            return RedirectToAction(nameof(Details), new { id });
        }

        vm.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await AddVmNoteAsync(id, "SetIpAddress", $"Updated IPv4 address to {res.Data!.Address}.");

        var groupNote = res.Data!.IpGroupId.HasValue ? " (matched IP group)" : "";
        TempData["Success"] = $"Updated VM IP address to {res.Data.Address}{groupNote}.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet("/Vm/Details/{id:guid}/Docker")]
    [HttpGet("/Vms/{id:guid}/Docker")]
    [Authorize(Roles = DbSeeder.AdminRole)]
    public async Task<IActionResult> Docker(Guid id)
    {
        var vm = await LoadVmForDockerAsync(id);
        if (vm == null) return NotFound();

        var dockerNode = await FindLinkedDockerHostNodeAsync(vm);
        AdminNodeDetailsViewModel? dockerModel = null;
        DockerAgentHostStatus? agentStatus = null;
        var agentStacks = new List<DockerAgentStackInfo>();

        if (dockerNode != null)
        {
            var isAgentNode = !string.IsNullOrWhiteSpace(dockerNode.DockerAgentUrl) || dockerNode.Port == 8543;
            if (isAgentNode)
            {
                agentStatus = await _dockerAgent.GetHostStatusAsync(dockerNode);
                if (agentStatus.IsOnline)
                {
                    try
                    {
                        agentStacks = await _dockerAgent.ListStacksAsync(dockerNode);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to list DockerAgent stacks for {Node}", dockerNode.Name);
                    }
                }

                dockerModel = new AdminNodeDetailsViewModel
                {
                    Node = dockerNode,
                    LiveStatus = new ProxmoxNodeStatus
                    {
                        IsOnline = agentStatus.IsOnline,
                        ErrorMessage = agentStatus.ErrorMessage,
                        Version = $"Docker {agentStatus.DockerVersion} · Agent {agentStatus.AgentVersion}",
                        CpuCores = agentStatus.CpuCores,
                        CpuModel = $"{agentStatus.OperatingSystem} ({agentStatus.Architecture})",
                        MemoryTotalBytes = agentStatus.MemoryTotalBytes
                    },
                    Vms = new List<EazyHost.Core.Entities.VirtualMachine>(),
                    Docker = null,
                    AgentStatus = agentStatus,
                    AgentStacks = agentStacks
                };
            }
            else
            {
                var status = await _docker.TestConnectionAsync(dockerNode);
                var overview = status.IsOnline ? await _docker.GetOverviewAsync(dockerNode) : null;
                dockerModel = new AdminNodeDetailsViewModel
                {
                    Node = dockerNode,
                    LiveStatus = status,
                    Vms = new List<EazyHost.Core.Entities.VirtualMachine>(),
                    Docker = overview
                };
            }
        }

        var vmDetails = new VmDetailsViewModel
        {
            Vm = vm,
            IsOwnerOrAdmin = true
        };

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("Virtual Machines", "/Vms"),
            new(vm.Hostname, $"/Vms/{vm.Id}"),
            new("Docker")
        };

        return View("~/Views/Vm/Docker.cshtml", new VmDockerViewModel
        {
            VmDetails = vmDetails,
            DockerHostNode = dockerNode,
            DockerHostModel = dockerModel,
            AgentStatus = agentStatus,
            AgentStacks = agentStacks
        });
    }

    [HttpPost("/Vm/Details/{id:guid}/Docker/Enable")]
    [HttpPost("/Vms/{id:guid}/Docker/Enable")]
    [Authorize(Roles = DbSeeder.AdminRole)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EnableDockerHostRole(Guid id)
    {
        var vm = await LoadVmForDockerAsync(id);
        if (vm == null) return NotFound();

        var existing = await FindLinkedDockerHostNodeAsync(vm);
        if (existing == null)
        {
            var host = !string.IsNullOrWhiteSpace(vm.AssignedIp?.Address) ? vm.AssignedIp.Address : vm.Hostname;
            var keyBytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
            var apiKey = Convert.ToBase64String(keyBytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');

            existing = new EazyHost.Core.Entities.ProxmoxNode
            {
                Name = vm.Hostname,
                NodeName = vm.Hostname,
                Host = host,
                Port = 8543,
                HypervisorType = HypervisorType.DockerHost,
                ProxmoxClusterId = vm.ProxmoxNode?.ProxmoxClusterId,
                DockerAgentUrl = $"http://{host}:8543",
                DockerStacksPath = "/opt/eazyhost/stacks",
                ApiTokenSecret = apiKey,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            _db.ProxmoxNodes.Add(existing);
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Enabled DockerHost role for '{vm.Hostname}'.";
        }
        else if (!existing.IsActive)
        {
            existing.IsActive = true;
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Re-enabled DockerHost role for '{vm.Hostname}'.";
        }

        return Redirect($"/Vm/Details/{id}/Docker");
    }

    [HttpPost("/Vm/Details/{id:guid}/Docker/Disable")]
    [HttpPost("/Vms/{id:guid}/Docker/Disable")]
    [Authorize(Roles = DbSeeder.AdminRole)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DisableDockerHostRole(Guid id)
    {
        var vm = await LoadVmForDockerAsync(id);
        if (vm == null) return NotFound();

        var existing = await FindLinkedDockerHostNodeAsync(vm);
        if (existing != null)
        {
            var hasApps = await _db.DockerAppInstances.AnyAsync(a => a.DockerHostNodeId == existing.Id);
            if (hasApps)
            {
                existing.IsActive = false;
                TempData["Success"] = $"Disabled DockerHost '{existing.Name}' (kept record because Docker Apps are linked).";
            }
            else
            {
                _db.ProxmoxNodes.Remove(existing);
                TempData["Success"] = $"Removed DockerHost role from '{vm.Hostname}'.";
            }
            await _db.SaveChangesAsync();
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    private Task<EazyHost.Core.Entities.VirtualMachine?> LoadVmForDockerAsync(Guid id) =>
        _db.VirtualMachines
            .Include(v => v.ProxmoxNode).ThenInclude(n => n.ProxmoxCluster)
            .Include(v => v.AssignedIp)
            .Include(v => v.OsTemplate)
            .Include(v => v.VmPlan)
            .Include(v => v.Project).ThenInclude(p => p!.Members)
            .Include(v => v.Shares)
            .FirstOrDefaultAsync(v => v.Id == id && v.Status != VmStatus.Deleted);

    private async Task<EazyHost.Core.Entities.ProxmoxNode?> FindLinkedDockerHostNodeAsync(EazyHost.Core.Entities.VirtualMachine vm)
    {
        var ip = vm.AssignedIp?.Address?.Trim();
        var host = vm.Hostname.Trim();

        var nodes = await _db.ProxmoxNodes
            .Where(n => n.HypervisorType == HypervisorType.DockerHost)
            .ToListAsync();

        if (!string.IsNullOrWhiteSpace(ip))
        {
            var byIp = nodes.FirstOrDefault(n =>
                string.Equals(n.Host.Trim(), ip, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(n.DockerAgentUrl) && n.DockerAgentUrl.Contains(ip, StringComparison.OrdinalIgnoreCase)));
            if (byIp != null) return byIp;
        }

        return nodes.FirstOrDefault(n =>
            string.Equals(n.NodeName.Trim(), host, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(n.Name.Trim(), host, StringComparison.OrdinalIgnoreCase));
    }

    [HttpPost("/Vms/Rename")]
    [HttpPost("/Vm/Rename")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Rename(Guid id, string hostname, string? hostnameSuffix = null)
    {
        if (string.IsNullOrWhiteSpace(hostname))
        {
            TempData["Error"] = "Hostname cannot be empty.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var vm = await _db.VirtualMachines
            .Include(v => v.ProxmoxNode)
            .FirstOrDefaultAsync(v => v.Id == id && (IsAdmin || v.UserId == UserId));
        if (vm == null) return NotFound();

        var oldHostname = vm.Hostname;
        var newHostname = hostname.Trim();

        if (vm.ProjectId.HasValue)
        {
            var projectSuffixes = await _db.ProjectVmSuffixes
                .Where(s => s.ProjectId == vm.ProjectId.Value)
                .Select(s => s.Suffix)
                .ToListAsync();

            if (projectSuffixes.Count > 0)
            {
                var chosenSuffix = projectSuffixes.FirstOrDefault(s =>
                    s.Equals((hostnameSuffix ?? string.Empty).Trim().TrimStart('.').TrimEnd('.'), StringComparison.OrdinalIgnoreCase));
                if (chosenSuffix == null)
                {
                    TempData["Error"] = "Please select a hostname suffix from the VM's project.";
                    return RedirectToAction(nameof(Details), new { id });
                }

                newHostname = ComposeHostnameWithSuffix(newHostname, chosenSuffix, projectSuffixes);
            }
        }

        vm.Hostname = newHostname;
        vm.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        string? proxmoxWarning = null;
        if (vm.ProxmoxNode.HypervisorType == HypervisorType.Proxmox && vm.ProxmoxVmId.HasValue)
        {
            try
            {
                await _proxmox.UpdateVmConfigAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value, new Dictionary<string, string>
                {
                    ["name"] = newHostname
                });
                _cache.Remove(ClusterSpecsCacheKey(vm.ProxmoxNode.HypervisorType, vm.ProxmoxNode.ProxmoxClusterId, vm.ProxmoxNodeId));
            }
            catch (Exception ex)
            {
                proxmoxWarning = ex.Message;
            }
        }

        await AddVmNoteAsync(id, "Rename", $"Renamed VM from '{oldHostname}' to '{newHostname}'.");

        TempData["Success"] = proxmoxWarning == null
            ? $"Renamed VM to '{vm.Hostname}'."
            : $"Renamed VM in EazyHost to '{vm.Hostname}' (Proxmox rename warning: {proxmoxWarning}).";
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<EazyHost.Core.Entities.VirtualMachine?> LoadProxmoxVmForHardwareEditAsync(Guid id)
    {
        var vm = await _db.VirtualMachines
            .Include(v => v.ProxmoxNode)
            .Include(v => v.Project).ThenInclude(p => p!.Members)
            .Include(v => v.Project).ThenInclude(p => p!.VirtualMachines)
            .FirstOrDefaultAsync(v => v.Id == id);
        if (vm == null || vm.ProxmoxNode.HypervisorType != HypervisorType.Proxmox || !vm.ProxmoxVmId.HasValue)
            return null;

        var myRole = vm.Project?.Members.FirstOrDefault(m => m.UserId == UserId)?.Role;
        return IsAdmin || vm.UserId == UserId || myRole is ProjectRole.Owner or ProjectRole.Admin ? vm : null;
    }

    private static async Task<T?> SafeFetchAsync<T>(Func<Task<T>> fetcher, Action<Exception> onError)
    {
        try { return await fetcher(); }
        catch (Exception ex) { onError(ex); return default; }
    }

    [HttpPost("/Vms/Snapshots/Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateSnapshot(Guid id, string name, string? description, bool includeRam = false)
    {
        var res = await _vmService.CreateSnapshotAsync(UserId, id, name, description, includeRam, IsAdmin);
        if (res.Success) await AddVmNoteAsync(id, "Snapshot", $"Created snapshot '{name}'.");
        TempData[res.Success ? "Success" : "Error"] = res.Success ? $"Snapshot '{name}' created." : res.Error;
        return RedirectToAction(nameof(Details), new { id, tab = "backups" });
    }

    [HttpPost("/Vms/Snapshots/Rollback")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RollbackSnapshot(Guid id, string snapshotName)
    {
        var res = await _vmService.RollbackSnapshotAsync(UserId, id, snapshotName, IsAdmin);
        if (res.Success)
        {
            await InvalidateVmSpecsCacheAsync(id);
            await AddVmNoteAsync(id, "SnapshotRollback", $"Rolled back VM to snapshot '{snapshotName}'.");
        }
        TempData[res.Success ? "Success" : "Error"] = res.Success ? $"Rolled back VM to snapshot '{snapshotName}'." : res.Error;
        return RedirectToAction(nameof(Details), new { id, tab = "backups" });
    }

    [HttpPost("/Vms/Snapshots/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSnapshot(Guid id, string snapshotName)
    {
        var res = await _vmService.DeleteSnapshotAsync(UserId, id, snapshotName, IsAdmin);
        if (res.Success) await AddVmNoteAsync(id, "SnapshotDelete", $"Deleted snapshot '{snapshotName}'.");
        TempData[res.Success ? "Success" : "Error"] = res.Success ? $"Deleted snapshot '{snapshotName}'." : res.Error;
        return RedirectToAction(nameof(Details), new { id, tab = "backups" });
    }

    [HttpPost("/Vms/Backups/Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateBackup(Guid id, string storage, string mode = "snapshot", string? notes = null)
    {
        var res = await _vmService.CreateBackupAsync(UserId, id, storage, mode, notes, IsAdmin);
        if (res.Success) await AddVmNoteAsync(id, "Backup", $"Started backup to {storage} ({mode} mode).");
        TempData[res.Success ? "Success" : "Error"] = res.Success ? $"Backup started to {storage} ({mode} mode)." : res.Error;
        return RedirectToAction(nameof(Details), new { id, tab = "backups" });
    }

    [HttpPost("/Vms/Backups/Restore")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RestoreBackup(Guid id, string backupVolId)
    {
        var res = await _vmService.RestoreBackupAsync(UserId, id, backupVolId, IsAdmin);
        if (res.Success)
        {
            await InvalidateVmSpecsCacheAsync(id);
            await AddVmNoteAsync(id, "BackupRestore", $"Restored VM from backup '{backupVolId}'.");
        }
        TempData[res.Success ? "Success" : "Error"] = res.Success ? "VM restored from backup successfully. You can now start the VM." : res.Error;
        return RedirectToAction(nameof(Details), new { id, tab = "backups" });
    }

    [HttpGet("/Vms/{id:guid}/Settings")]
    [HttpGet("/Vm/Settings/{id:guid}")]
    public async Task<IActionResult> Settings(Guid id)
    {
        var vm = await _db.VirtualMachines
            .Include(v => v.User)
            .Include(v => v.VmPlan)
            .Include(v => v.OsTemplate)
            .Include(v => v.AssignedIp)
            .Include(v => v.Project).ThenInclude(p => p!.Members)
            .Include(v => v.Project).ThenInclude(p => p!.VirtualMachines)
            .Include(v => v.ProxmoxNode).ThenInclude(n => n.ProxmoxCluster)
            .Include(v => v.Shares).ThenInclude(s => s.SharedWithUser)
            .FirstOrDefaultAsync(v => v.Id == id);
        if (vm == null) return NotFound();

        var myProjectRole = vm.Project?.Members.FirstOrDefault(m => m.UserId == UserId)?.Role;
        var isOwnerOrAdmin = IsAdmin || vm.UserId == UserId || myProjectRole is ProjectRole.Owner or ProjectRole.Admin;
        var myShare = vm.Shares.FirstOrDefault(s => s.SharedWithUserId == UserId);
        if (!isOwnerOrAdmin && myShare?.Permission != VmSharePermission.CoAdmin)
            return Forbid();

        var model = new VmDetailsViewModel
        {
            Vm = vm,
            IsOwnerOrAdmin = isOwnerOrAdmin,
            MySharePermission = myShare?.Permission,
            MyProjectRole = myProjectRole,
            Shares = vm.Shares.OrderBy(s => s.SharedAt).ToList(),
            Templates = await _db.OsTemplates
                .Where(t => t.IsActive && t.ProxmoxClusterId == vm.ProxmoxNode.ProxmoxClusterId)
                .OrderBy(t => t.SortOrder)
                .ToListAsync(),
            Plans = await _db.VmPlans
                .Where(p => p.IsActive)
                .OrderBy(p => p.SortOrder)
                .ToListAsync(),
            MigrationTargetNodes = vm.ProxmoxNode.HypervisorType == HypervisorType.Proxmox
                ? await _db.ProxmoxNodes
                    .Where(n => n.IsActive &&
                                n.HypervisorType == HypervisorType.Proxmox &&
                                n.ProxmoxClusterId == vm.ProxmoxNode.ProxmoxClusterId &&
                                n.Id != vm.ProxmoxNodeId)
                    .OrderBy(n => n.NodeName)
                    .ToListAsync()
                : new List<EazyHost.Core.Entities.ProxmoxNode>(),
            ProxmoxTargetNodes = vm.ProxmoxNode.HypervisorType == HypervisorType.HyperV
                ? await _db.ProxmoxNodes
                    .Include(n => n.ProxmoxCluster)
                    .Where(n => n.IsActive && n.HypervisorType == HypervisorType.Proxmox)
                    .OrderBy(n => n.Name)
                    .ToListAsync()
                : new List<EazyHost.Core.Entities.ProxmoxNode>(),
            MigrationJobs = vm.ProxmoxNode.HypervisorType == HypervisorType.HyperV
                ? await LoadVmMigrationJobsSafeAsync(vm.Id)
                : new List<EazyHost.Core.Entities.VmMigrationJob>()
        };

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("Virtual Machines", "/Vms"),
            new(vm.Hostname, $"/Vms/{vm.Id}"),
            new("Settings")
        };

        return View(model);
    }

    private async Task<List<EazyHost.Core.Entities.VmMigrationJob>> LoadVmMigrationJobsSafeAsync(Guid vmId)
    {
        try
        {
            return await _db.VmMigrationJobs
                .Include(j => j.TargetNode)
                .Include(j => j.TargetVirtualMachine)
                .Where(j => j.SourceVirtualMachineId == vmId)
                .OrderByDescending(j => j.CreatedAt)
                .Take(10)
                .ToListAsync();
        }
        catch
        {
            return new List<EazyHost.Core.Entities.VmMigrationJob>();
        }
    }

    private IActionResult RedirectAfterVmAction(Guid id, string? returnUrl) =>
        !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Details), new { id });

    [HttpPost("/Vms/Resize")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Resize(Guid id, Guid planId, bool autoReboot = true, string? returnUrl = null)
    {
        var res = await _vmService.ResizeVmAsync(UserId, id, planId, autoReboot, IsAdmin);
        if (res.Success)
        {
            await InvalidateVmSpecsCacheAsync(id);
            await AddVmNoteAsync(id, "Resize", $"Resized VM profile (autoReboot={autoReboot}).");
            TempData["Success"] = autoReboot
                ? "VM resized to the selected hardware profile and rebooted to apply CPU/RAM."
                : "VM resized to the selected hardware profile. CPU/RAM changes take effect on next power cycle.";
        }
        else
            TempData["Error"] = res.Error;

        return RedirectAfterVmAction(id, returnUrl);
    }

    [HttpPost("/Vms/Migrate")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Migrate(Guid id, Guid targetNodeId, string? targetStorage, bool online = true, string? returnUrl = null)
    {
        var res = await _vmService.MigrateVmAsync(UserId, id, new VmMigrateRequest
        {
            TargetNodeId = targetNodeId,
            TargetStorage = targetStorage,
            Online = online
        }, IsAdmin);

        if (res.Success)
        {
            await InvalidateVmSpecsCacheAsync(id);
            await AddVmNoteAsync(id, "Migrate", $"Queued {(online ? "live" : "offline")} migration to node {targetNodeId}.");
            TempData["Success"] = online
                ? "Live VM migration queued. The VM will move to the selected node shortly."
                : "Offline VM migration queued. The VM will shut down, migrate, and restart on the target node.";
        }
        else
        {
            TempData["Error"] = res.Error;
        }

        return RedirectAfterVmAction(id, returnUrl);
    }

    [HttpPost("/Vms/Hardware/Compute")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateCompute(Guid id, ProxmoxUpdateComputeRequest request)
    {
        var vm = await LoadProxmoxVmForHardwareEditAsync(id);
        if (vm == null) return Forbid();

        if (request.Cores is < 1 or > 128 || request.Sockets is < 1 or > 8 || request.MemoryMb is < 256 or > 1048576)
        {
            TempData["Error"] = "Invalid CPU or Memory values.";
            return RedirectToAction(nameof(Details), new { id });
        }

        try
        {
            var parameters = new Dictionary<string, string>
            {
                ["sockets"] = request.Sockets.ToString(),
                ["cores"] = request.Cores.ToString(),
                ["cpu"] = string.IsNullOrWhiteSpace(request.CpuType) ? "x86-64-v2-AES" : request.CpuType.Trim(),
                ["memory"] = request.MemoryMb.ToString()
            };
            if (request.BalloonMb.HasValue && request.BalloonMb.Value >= 0 && request.BalloonMb.Value <= request.MemoryMb)
                parameters["balloon"] = request.BalloonMb.Value.ToString();

            await _proxmox.UpdateVmConfigAsync(vm.ProxmoxNode, vm.ProxmoxVmId!.Value, parameters);
            if (request.RebootNow && vm.Status == VmStatus.Running)
                await _proxmox.PowerActionAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value, VmPowerAction.Reboot);
            _cache.Remove(ClusterSpecsCacheKey(vm.ProxmoxNode.HypervisorType, vm.ProxmoxNode.ProxmoxClusterId, vm.ProxmoxNodeId));

            TempData["Success"] = request.RebootNow && vm.Status == VmStatus.Running
                ? "Updated CPU/Memory and sent reboot command to apply changes."
                : "Updated CPU/Memory configuration on Proxmox.";
        }
        catch (Exception ex)
        {
            TempData["Error"] = $"Failed to update CPU/Memory: {ex.Message}";
        }

        return RedirectToAction(nameof(Details), new { id, tab = "hardware" });
    }

    [HttpPost("/Vms/{id:guid}/Hardware/Resize")]
    [HttpPost("/Vm/Details/{id:guid}/Hardware/Resize")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResizeHardwareModal(
        Guid id,
        int sockets,
        int cores,
        int memoryMb,
        string? diskKey = null,
        int diskAddGb = 0,
        bool rebootNow = false)
    {
        var vm = await LoadProxmoxVmForHardwareEditAsync(id);
        if (vm == null) return Forbid();

        if (sockets is < 1 or > 8 || cores is < 1 or > 128 || memoryMb is < 256 or > 1048576)
        {
            TempData["Error"] = "Invalid CPU or Memory values (Sockets 1-8, Cores 1-128, Memory 256-1048576 MB).";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (diskAddGb is < 0 or > 4096)
        {
            TempData["Error"] = "Disk expansion is grow-only and must be between 0 GB and 4096 GB.";
            return RedirectToAction(nameof(Details), new { id });
        }

        try
        {
            var currentCfg = await _proxmox.GetVmHardwareConfigAsync(vm.ProxmoxNode, vm.ProxmoxVmId!.Value);
            var oldVcpu = currentCfg.Sockets * currentCfg.Cores;
            var newVcpu = sockets * cores;
            var cpuChanged = sockets != currentCfg.Sockets || cores != currentCfg.Cores;
            var memChanged = memoryMb != currentCfg.MemoryMb;
            var diskChanged = diskAddGb > 0 && !string.IsNullOrWhiteSpace(diskKey);

            if (!cpuChanged && !memChanged && !diskChanged)
            {
                TempData["Error"] = "No hardware changes detected.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (memChanged && memoryMb > currentCfg.MemoryMb)
            {
                var nodeStatus = await _proxmox.TestConnectionAsync(vm.ProxmoxNode);
                var requestedBytes = memoryMb * 1024L * 1024L;
                if (nodeStatus.IsOnline && nodeStatus.MemoryTotalBytes > 0 && requestedBytes > nodeStatus.MemoryTotalBytes)
                {
                    var hostGb = nodeStatus.MemoryTotalBytes / (1024.0 * 1024.0 * 1024.0);
                    TempData["Error"] = $"Requested memory ({memoryMb / 1024.0:0.#} GB) exceeds host '{vm.ProxmoxNode.NodeName}' total memory ({hostGb:0.#} GB).";
                    return RedirectToAction(nameof(Details), new { id });
                }
            }

            var changes = new List<string>();
            if (cpuChanged || memChanged)
            {
                var parameters = new Dictionary<string, string>();
                if (cpuChanged)
                {
                    parameters["sockets"] = sockets.ToString();
                    parameters["cores"] = cores.ToString();
                    changes.Add($"CPU: {oldVcpu} ({currentCfg.Sockets}×{currentCfg.Cores}) → {newVcpu} ({sockets}×{cores}) vCPU");
                }
                if (memChanged)
                {
                    parameters["memory"] = memoryMb.ToString();
                    if (currentCfg.BalloonMb.HasValue && currentCfg.BalloonMb.Value > memoryMb)
                        parameters["balloon"] = memoryMb.ToString();
                    changes.Add($"Memory: {currentCfg.MemoryMb / 1024.0:0.#} GB → {memoryMb / 1024.0:0.#} GB");
                }
                await _proxmox.UpdateVmConfigAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value, parameters);
            }

            if (diskChanged)
            {
                var cleanKey = diskKey!.Trim();
                await _proxmox.ResizeDiskByDeltaAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value, cleanKey, diskAddGb);
                var oldDisk = currentCfg.Disks.FirstOrDefault(d => d.Key.Equals(cleanKey, StringComparison.OrdinalIgnoreCase))?.Size ?? "unknown";
                changes.Add($"Disk {cleanKey}: {oldDisk} (+{diskAddGb} GB)");
            }

            var didReboot = false;
            if ((cpuChanged || memChanged) && rebootNow && vm.Status == VmStatus.Running)
            {
                await _proxmox.PowerActionAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value, VmPowerAction.Reboot);
                didReboot = true;
            }

            _cache.Remove(ClusterSpecsCacheKey(vm.ProxmoxNode.HypervisorType, vm.ProxmoxNode.ProxmoxClusterId, vm.ProxmoxNodeId));

            var summary = string.Join("; ", changes);
            _db.SystemLogs.Add(new EazyHost.Core.Entities.SystemLog
            {
                Level = "Info",
                Category = "VM",
                Action = "ResizeHardware",
                Message = $"Resized hardware for {vm.Hostname}: {summary}",
                Details = JsonSerializer.Serialize(new
                {
                    vmId = vm.Id,
                    hostname = vm.Hostname,
                    oldSockets = currentCfg.Sockets,
                    oldCores = currentCfg.Cores,
                    oldMemoryMb = currentCfg.MemoryMb,
                    newSockets = sockets,
                    newCores = cores,
                    newMemoryMb = memoryMb,
                    diskKey = diskChanged ? diskKey!.Trim() : null,
                    diskAddGb,
                    rebootTriggered = didReboot
                }),
                UserId = UserId,
                UserName = User.Identity?.Name,
                EntityType = "VirtualMachine",
                EntityId = vm.Id.ToString(),
                HttpMethod = "POST",
                RequestPath = Request.Path,
                Source = "Web"
            });
            await _db.SaveChangesAsync();
            await AddVmNoteAsync(id, "ResizeHardware", $"Resized hardware: {summary}{(didReboot ? " (reboot triggered)" : "")}");

            TempData["Success"] = didReboot
                ? $"Updated hardware ({summary}) and sent reboot command."
                : $"Updated hardware ({summary}).";
        }
        catch (Exception ex)
        {
            TempData["Error"] = $"Failed to resize hardware: {ex.Message}";
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("/Vms/Hardware/ResizeDisk")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResizeDisk(Guid id, string diskKey, int addGb)
    {
        var vm = await LoadProxmoxVmForHardwareEditAsync(id);
        if (vm == null) return Forbid();

        if (string.IsNullOrWhiteSpace(diskKey) || addGb is < 1 or > 4096)
        {
            TempData["Error"] = "Disk expansion must be between 1 GB and 4096 GB.";
            return RedirectToAction(nameof(Details), new { id });
        }

        try
        {
            await _proxmox.ResizeDiskByDeltaAsync(vm.ProxmoxNode, vm.ProxmoxVmId!.Value, diskKey.Trim(), addGb);
            _cache.Remove(ClusterSpecsCacheKey(vm.ProxmoxNode.HypervisorType, vm.ProxmoxNode.ProxmoxClusterId, vm.ProxmoxNodeId));
            TempData["Success"] = $"Expanded disk {diskKey} by +{addGb} GB on Proxmox.";
        }
        catch (Exception ex)
        {
            TempData["Error"] = $"Failed to resize disk {diskKey}: {ex.Message}";
        }

        return RedirectToAction(nameof(Details), new { id, tab = "hardware" });
    }

    [HttpPost("/Vms/Hardware/AddDisk")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddDisk(Guid id, ProxmoxAddDiskRequest request)
    {
        var vm = await LoadProxmoxVmForHardwareEditAsync(id);
        if (vm == null) return Forbid();

        if (request.SizeGb is < 1 or > 8192)
        {
            TempData["Error"] = "New disk size must be between 1 GB and 8192 GB.";
            return RedirectToAction(nameof(Details), new { id });
        }

        try
        {
            var newKey = await _proxmox.AddDiskAsync(vm.ProxmoxNode, vm.ProxmoxVmId!.Value, request);
            _cache.Remove(ClusterSpecsCacheKey(vm.ProxmoxNode.HypervisorType, vm.ProxmoxNode.ProxmoxClusterId, vm.ProxmoxNodeId));
            TempData["Success"] = $"Attached new {request.SizeGb} GB disk ({newKey}) on Proxmox.";
        }
        catch (Exception ex)
        {
            TempData["Error"] = $"Failed to attach disk: {ex.Message}";
        }

        return RedirectToAction(nameof(Details), new { id, tab = "hardware" });
    }

    [HttpPost("/Vms/Hardware/Nic")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateNic(Guid id, ProxmoxUpdateNicRequest request)
    {
        var vm = await LoadProxmoxVmForHardwareEditAsync(id);
        if (vm == null) return Forbid();

        var nicKey = string.IsNullOrWhiteSpace(request.NicKey) ? "net0" : request.NicKey.Trim();
        var model = string.IsNullOrWhiteSpace(request.Model) ? "virtio" : request.Model.Trim();
        var bridge = string.IsNullOrWhiteSpace(request.Bridge) ? vm.ProxmoxNode.BridgeName : request.Bridge.Trim();

        var parts = new List<string>
        {
            string.IsNullOrWhiteSpace(request.MacAddress) ? model : $"{model}={request.MacAddress.Trim()}",
            $"bridge={bridge}"
        };
        if (request.VlanTag is >= 1 and <= 4094) parts.Add($"tag={request.VlanTag.Value}");
        if (request.Firewall) parts.Add("firewall=1");
        if (request.LinkDown) parts.Add("link_down=1");

        try
        {
            await _proxmox.UpdateVmConfigAsync(vm.ProxmoxNode, vm.ProxmoxVmId!.Value, new Dictionary<string, string>
            {
                [nicKey] = string.Join(",", parts)
            });
            TempData["Success"] = $"Updated network adapter {nicKey} on Proxmox.";
        }
        catch (Exception ex)
        {
            TempData["Error"] = $"Failed to update {nicKey}: {ex.Message}";
        }

        return RedirectToAction(nameof(Details), new { id, tab = "hardware" });
    }

    [HttpPost("/Vms/Hardware/Options")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateOptions(Guid id, ProxmoxUpdateOptionsRequest request)
    {
        var vm = await LoadProxmoxVmForHardwareEditAsync(id);
        if (vm == null) return Forbid();

        try
        {
            var cdKey = string.IsNullOrWhiteSpace(request.CdRomKey) ? "ide2" : request.CdRomKey.Trim();
            var cdVal = string.IsNullOrWhiteSpace(request.IsoVolume) ? "none,media=cdrom" : $"{request.IsoVolume.Trim()},media=cdrom";
            var parameters = new Dictionary<string, string>
            {
                ["onboot"] = request.StartOnBoot ? "1" : "0",
                ["agent"] = request.QemuAgentEnabled ? "1" : "0",
                [cdKey] = cdVal
            };

            await _proxmox.UpdateVmConfigAsync(vm.ProxmoxNode, vm.ProxmoxVmId!.Value, parameters);
            if (request.RebootNow && vm.Status == VmStatus.Running)
                await _proxmox.PowerActionAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value, VmPowerAction.Reboot);
            _cache.Remove(ClusterSpecsCacheKey(vm.ProxmoxNode.HypervisorType, vm.ProxmoxNode.ProxmoxClusterId, vm.ProxmoxNodeId));

            TempData["Success"] = request.RebootNow && vm.Status == VmStatus.Running
                ? "Updated Boot/Agent/ISO options and sent reboot command."
                : "Updated Boot, QEMU Guest Agent, and CD/DVD ISO options.";
        }
        catch (Exception ex)
        {
            TempData["Error"] = $"Failed to update options: {ex.Message}";
        }

        return RedirectToAction(nameof(Details), new { id, tab = "hardware" });
    }

    [HttpPost("/Vms/Share")]
    [HttpPost("/Vm/Share")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Share(Guid id, string email, VmSharePermission permission, string? returnUrl = null)
    {
        var res = await _vmService.ShareVmAsync(UserId, id, email, permission, IsAdmin);
        if (res.Success)
        {
            await AddVmNoteAsync(id, "Share", $"Shared VM with {email} ({permission}).");
            TempData["Success"] = $"Shared VM with {email} ({permission}).";
        }
        else
            TempData["Error"] = res.Error;

        return RedirectAfterVmAction(id, returnUrl);
    }

    [HttpPost("/Vms/Unshare")]
    [HttpPost("/Vm/Unshare")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unshare(Guid id, string targetUserId, string? returnUrl = null)
    {
        var res = await _vmService.UnshareVmAsync(UserId, id, targetUserId, IsAdmin);
        if (res.Success)
        {
            await AddVmNoteAsync(id, "Unshare", $"Revoked shared access for user {targetUserId}.");
            TempData["Success"] = "Revoked shared access.";
        }
        else
            TempData["Error"] = res.Error;

        return RedirectAfterVmAction(id, returnUrl);
    }

    [HttpGet("/Vms/Stats/{id:guid}")]
    [HttpGet("/Vm/Stats/{id:guid}")]
    public async Task<IActionResult> Stats(Guid id)
    {
        var vm = await _db.VirtualMachines
            .Include(v => v.ProxmoxNode)
            .Include(v => v.AssignedIp)
            .Include(v => v.Shares)
            .Include(v => v.Project).ThenInclude(p => p!.Members)
            .Include(v => v.Project).ThenInclude(p => p!.VirtualMachines)
            .FirstOrDefaultAsync(v => v.Id == id && (
                IsAdmin || v.UserId == UserId ||
                v.Shares.Any(s => s.SharedWithUserId == UserId) ||
                (v.ProjectId != null && v.Project!.Members.Any(m => m.UserId == UserId))));

        if (vm == null) return NotFound();

        var isProvisioned = vm.ProxmoxNode.HypervisorType == HypervisorType.HyperV
            ? !string.IsNullOrWhiteSpace(vm.ExternalVmId)
            : vm.ProxmoxVmId.HasValue;

        if (!isProvisioned || vm.Status is VmStatus.Pending or VmStatus.Provisioning or VmStatus.Rebuilding or VmStatus.Deleting or VmStatus.Deleted)
        {
            return Json(new
            {
                dbStatus = vm.Status.ToString(),
                proxmoxVmId = vm.ProxmoxVmId,
                externalVmId = vm.ExternalVmId,
                ipAddress = vm.AssignedIp?.Address,
                lastError = vm.LastError,
                stats = (object?)null
            });
        }

        var statsResult = await _vmService.GetVmStatsAsync(UserId, id, IsAdmin);
        return Json(new
        {
            dbStatus = vm.Status.ToString(),
            proxmoxVmId = vm.ProxmoxVmId,
            externalVmId = vm.ExternalVmId,
            ipAddress = vm.AssignedIp?.Address,
            lastError = vm.LastError,
            stats = statsResult.Success ? statsResult.Data : null,
            statsError = statsResult.Error
        });
    }

    [HttpGet("/Vms/{id:guid}/Rdp")]
    [HttpGet("/Vm/DownloadRdp/{id:guid}")]
    public async Task<IActionResult> DownloadRdp(Guid id, string mode = "vmconnect")
    {
        var vm = await _db.VirtualMachines
            .Include(v => v.ProxmoxNode)
            .Include(v => v.AssignedIp)
            .Include(v => v.Shares)
            .FirstOrDefaultAsync(v => v.Id == id && (
                IsAdmin || v.UserId == UserId ||
                v.Shares.Any(s => s.SharedWithUserId == UserId && s.Permission != VmSharePermission.Viewer) ||
                (v.ProjectId != null && v.Project!.Members.Any(m => m.UserId == UserId && m.Role >= ProjectRole.Operator))));

        if (vm == null) return NotFound();

        string rdp;
        string fileName;
        if (mode.Equals("guest", StringComparison.OrdinalIgnoreCase))
        {
            var ip = vm.AssignedIp?.Address ?? vm.Hostname;
            rdp = $"full address:s:{ip}\r\nusername:s:{vm.RootUsername}\r\nprompt for credentials:i:1\r\nadministrative session:i:1\r\n";
            fileName = $"{vm.Hostname}-rdp.rdp";
        }
        else
        {
            var host = vm.ProxmoxNode.Host.Replace("https://", "", StringComparison.OrdinalIgnoreCase)
                .Replace("http://", "", StringComparison.OrdinalIgnoreCase)
                .Split(':')[0];
            rdp = $"full address:s:{host}\r\nserver port:i:2179\r\nvmconnect:i:1\r\npcb:s:{vm.ExternalVmId}\r\nnegotiate security layer:i:0\r\nauthentication level:i:0\r\n";
            fileName = $"{vm.Hostname}-vmconnect.rdp";
        }

        return File(System.Text.Encoding.UTF8.GetBytes(rdp), "application/x-rdp", fileName);
    }

    [HttpPost("/Vms/Power")]
    [HttpPost("/Vm/Power")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Power(Guid id, VmPowerAction action)
    {
        var res = await _vmService.PowerActionAsync(UserId, id, action, IsAdmin);
        if (res.Success)
        {
            await InvalidateVmSpecsCacheAsync(id);
            await AddVmNoteAsync(id, action.ToString(), $"Power action: {action}.");
            TempData["Success"] = $"Sent '{action}' command to VM.";
        }
        else
            TempData["Error"] = res.Error;

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("/Vms/Rebuild")]
    [HttpPost("/Vm/Rebuild")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Rebuild(Guid id, Guid osTemplateId, string? rootUsername, string rootPassword, string? sshPublicKey, string? returnUrl = null)
    {
        var res = await _vmService.RebuildVmAsync(UserId, id, new VmRebuildRequest
        {
            OsTemplateId = osTemplateId,
            RootUsername = rootUsername,
            RootPassword = rootPassword,
            SshPublicKey = sshPublicKey
        }, IsAdmin);

        if (res.Success)
        {
            await AddVmNoteAsync(id, "Rebuild", $"Queued OS rebuild (template {osTemplateId}).");
            TempData["Success"] = "OS Rebuild queued! Your VM will be freshly re-imaged with the same IP.";
        }
        else
            TempData["Error"] = res.Error;

        return RedirectAfterVmAction(id, returnUrl);
    }

    [HttpPost("/Vms/{id:guid}/Notes/Add")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddNote(Guid id, string content, DateTime? noteDate = null)
    {
        if (!await CanManageVmNotesAsync(id)) return Forbid();
        if (string.IsNullOrWhiteSpace(content))
        {
            TempData["Error"] = "Note content cannot be empty.";
            return RedirectToAction(nameof(Details), new { id, tab = "notes" });
        }

        await AddVmNoteAsync(id, "Manual", content.Trim(), isAutoGenerated: false, noteDateUtc: noteDate?.ToUniversalTime());
        TempData["Success"] = "Added note.";
        return RedirectToAction(nameof(Details), new { id, tab = "notes" });
    }

    [HttpPost("/Vms/{id:guid}/Notes/Edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditNote(Guid id, Guid noteId, string content, DateTime? noteDate = null)
    {
        if (!await CanManageVmNotesAsync(id)) return Forbid();
        var note = await _db.VmNotes.FirstOrDefaultAsync(n => n.Id == noteId && n.VirtualMachineId == id);
        if (note == null) return NotFound();

        if (string.IsNullOrWhiteSpace(content))
        {
            TempData["Error"] = "Note content cannot be empty.";
            return RedirectToAction(nameof(Details), new { id, tab = "notes" });
        }

        note.Content = content.Trim();
        if (noteDate.HasValue) note.NoteDateUtc = noteDate.Value.ToUniversalTime();
        note.UpdatedAtUtc = DateTime.UtcNow;
        note.UpdatedByUserId = UserId;
        note.UpdatedByName = User.Identity?.Name ?? "User";
        await _db.SaveChangesAsync();

        TempData["Success"] = "Updated note.";
        return RedirectToAction(nameof(Details), new { id, tab = "notes" });
    }

    [HttpPost("/Vms/{id:guid}/Notes/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteNote(Guid id, Guid noteId)
    {
        if (!await CanManageVmNotesAsync(id)) return Forbid();
        var note = await _db.VmNotes.FirstOrDefaultAsync(n => n.Id == noteId && n.VirtualMachineId == id);
        if (note != null)
        {
            _db.VmNotes.Remove(note);
            await _db.SaveChangesAsync();
            TempData["Success"] = "Deleted note.";
        }
        return RedirectToAction(nameof(Details), new { id, tab = "notes" });
    }

    private async Task<bool> CanManageVmNotesAsync(Guid vmId)
    {
        if (IsAdmin) return true;
        var vm = await _db.VirtualMachines
            .Include(v => v.Shares)
            .Include(v => v.Project).ThenInclude(p => p!.Members)
            .FirstOrDefaultAsync(v => v.Id == vmId);
        if (vm == null) return false;
        if (vm.UserId == UserId) return true;
        var share = vm.Shares.FirstOrDefault(s => s.SharedWithUserId == UserId)?.Permission;
        if (share is VmSharePermission.Operator or VmSharePermission.CoAdmin) return true;
        var projRole = vm.Project?.Members.FirstOrDefault(m => m.UserId == UserId)?.Role;
        return projRole >= ProjectRole.Operator;
    }

    private async Task AddVmNoteAsync(Guid vmId, string actionType, string content, bool isAutoGenerated = true, DateTime? noteDateUtc = null)
    {
        var now = DateTime.UtcNow;
        _db.VmNotes.Add(new EazyHost.Core.Entities.VmNote
        {
            VirtualMachineId = vmId,
            ActionType = actionType,
            Content = content,
            IsAutoGenerated = isAutoGenerated,
            CreatedByUserId = UserId,
            CreatedByName = User.Identity?.Name ?? "System",
            NoteDateUtc = noteDateUtc ?? now,
            CreatedAtUtc = now
        });
        await _db.SaveChangesAsync();
    }

    [HttpPost("/Vms/Delete")]
    [HttpPost("/Vm/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id)
    {
        var res = await _vmService.DeleteVmAsync(UserId, id, IsAdmin);
        if (res.Success)
            TempData["Success"] = "VM deletion queued. The VM will be destroyed and its IP released.";
        else
            TempData["Error"] = res.Error;

        return RedirectToAction(nameof(Index));
    }

    [HttpGet("/Vms/{id:guid}/Console")]
    [HttpGet("/Vm/Console/{id:guid}")]
    public async Task<IActionResult> Console(Guid id)
    {
        var vm = await _db.VirtualMachines
            .Include(v => v.ProxmoxNode)
            .Include(v => v.AssignedIp)
            .Include(v => v.Shares)
            .Include(v => v.Project).ThenInclude(p => p!.Members)
            .Include(v => v.Project).ThenInclude(p => p!.VirtualMachines)
            .FirstOrDefaultAsync(v => v.Id == id && (
                IsAdmin || v.UserId == UserId ||
                v.Shares.Any(s => s.SharedWithUserId == UserId && s.Permission != VmSharePermission.Viewer) ||
                (v.ProjectId != null && v.Project!.Members.Any(m => m.UserId == UserId && m.Role >= ProjectRole.Operator))));

        if (vm == null)
        {
            TempData["Error"] = "Console is unavailable or requires Operator/CoAdmin access.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (vm.ProxmoxNode.HypervisorType == HypervisorType.HyperV)
        {
            if (string.IsNullOrWhiteSpace(vm.ExternalVmId))
            {
                TempData["Error"] = "Hyper-V VM GUID is not available yet.";
                return RedirectToAction(nameof(Details), new { id });
            }

            ViewBag.HyperVHost = ExtractCleanHost(vm.ProxmoxNode.Host);
            return View("HyperVConsole", vm);
        }

        if (vm.ProxmoxVmId == null)
        {
            TempData["Error"] = "Console is unavailable for this VM.";
            return RedirectToAction(nameof(Details), new { id });
        }

        try
        {
            var ticket = await _proxmox.CreateVncTicketAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value);
            ViewBag.VncTicket = ticket.Ticket;
            ViewBag.VncPort = ticket.Port;
            return View(vm);
        }
        catch (Exception ex)
        {
            TempData["Error"] = $"Failed to initialize VNC console: {ex.Message}";
            return RedirectToAction(nameof(Details), new { id });
        }
    }

    [HttpPost("/Vms/{id:guid}/Console/Session")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateHyperVConsoleSession(Guid id, [FromForm] string mode, [FromForm] string username, [FromForm] string password, [FromForm] string? domain, [FromForm] string? targetHost, [FromForm] int? targetPort, [FromForm] int width = 1280, [FromForm] int height = 800)
    {
        var vm = await _db.VirtualMachines
            .Include(v => v.ProxmoxNode)
            .Include(v => v.AssignedIp)
            .Include(v => v.Shares)
            .Include(v => v.Project).ThenInclude(p => p!.Members)
            .Include(v => v.Project).ThenInclude(p => p!.VirtualMachines)
            .FirstOrDefaultAsync(v => v.Id == id && (
                IsAdmin || v.UserId == UserId ||
                v.Shares.Any(s => s.SharedWithUserId == UserId && s.Permission != VmSharePermission.Viewer) ||
                (v.ProjectId != null && v.Project!.Members.Any(m => m.UserId == UserId && m.Role >= ProjectRole.Operator))));

        if (vm == null || vm.ProxmoxNode.HypervisorType != HypervisorType.HyperV)
            return Forbid();

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            return BadRequest(new { error = "Username and password are required." });

        var isVmConnect = !string.Equals(mode, "rdp", StringComparison.OrdinalIgnoreCase);
        var host = isVmConnect
            ? ExtractCleanHost(vm.ProxmoxNode.Host)
            : (!string.IsNullOrWhiteSpace(targetHost) ? targetHost.Trim() : vm.AssignedIp?.Address ?? string.Empty);

        if (string.IsNullOrWhiteSpace(host))
            return BadRequest(new { error = "Target host or IP address is required for Guest RDP." });

        var port = isVmConnect ? 2179 : (targetPort is > 0 and <= 65535 ? targetPort.Value : 3389);
        var clampedW = Math.Clamp(width, 640, 3840);
        var clampedH = Math.Clamp(height, 480, 2160);

        var token = _guac.IssueTicket(new GuacSessionTicket(
            VmId: vm.Id,
            UserId: UserId,
            IsVmConnect: isVmConnect,
            Hostname: host,
            Port: port,
            Username: username.Trim(),
            Password: password,
            Domain: string.IsNullOrWhiteSpace(domain) ? null : domain.Trim(),
            VmGuid: vm.ExternalVmId,
            Width: clampedW,
            Height: clampedH,
            ExpiresAt: DateTime.UtcNow.AddSeconds(60)));

        return Json(new { token });
    }

    [Route("/Vm/GuacWebSocket/{id:guid}")]
    public async Task GuacWebSocket(Guid id, string token)
    {
        if (!HttpContext.WebSockets.IsWebSocketRequest)
        {
            HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var ticket = _guac.ConsumeTicket(token, id, UserId);
        if (ticket == null)
        {
            HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        try
        {
            var requestedProtocol = HttpContext.WebSockets.WebSocketRequestedProtocols.FirstOrDefault();
            using var browserWs = requestedProtocol != null
                ? await HttpContext.WebSockets.AcceptWebSocketAsync(requestedProtocol)
                : await HttpContext.WebSockets.AcceptWebSocketAsync();

            await _guac.ProxyAsync(browserWs, ticket, HttpContext.RequestAborted);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Guacamole WebSocket proxy failed for Hyper-V VM {VmId} ({Host}:{Port})", id, ticket.Hostname, ticket.Port);
            if (!HttpContext.Response.HasStarted)
                HttpContext.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
    }

    private static string ExtractCleanHost(string rawHost) =>
        rawHost.Replace("https://", "", StringComparison.OrdinalIgnoreCase)
            .Replace("http://", "", StringComparison.OrdinalIgnoreCase)
            .Split('/')[0]
            .Split(':')[0]
            .Trim();

    [Route("/Vm/VncWebSocket/{id:guid}")]
    public async Task VncWebSocket(Guid id, string ticket, int port)
    {
        if (!HttpContext.WebSockets.IsWebSocketRequest)
        {
            HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var vm = await _db.VirtualMachines
            .Include(v => v.ProxmoxNode)
            .Include(v => v.Shares)
            .FirstOrDefaultAsync(v => v.Id == id && (
                IsAdmin || v.UserId == UserId ||
                v.Shares.Any(s => s.SharedWithUserId == UserId && s.Permission != VmSharePermission.Viewer) ||
                (v.ProjectId != null && v.Project!.Members.Any(m => m.UserId == UserId && m.Role >= ProjectRole.Operator))));

        if (vm == null || vm.ProxmoxVmId == null)
        {
            HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        try
        {
            using var proxmoxWs = await _proxmox.ConnectVncWebSocketAsync(
                vm.ProxmoxNode,
                vm.ProxmoxVmId.Value,
                new ProxmoxConsoleTicket { Ticket = ticket, Port = port },
                HttpContext.RequestAborted);

            var requestedProtocol = HttpContext.WebSockets.WebSocketRequestedProtocols.FirstOrDefault();
            using var browserWs = requestedProtocol != null
                ? await HttpContext.WebSockets.AcceptWebSocketAsync(requestedProtocol)
                : await HttpContext.WebSockets.AcceptWebSocketAsync();

            var ct = HttpContext.RequestAborted;
            var t1 = PumpWebSocketAsync(browserWs, proxmoxWs, ct);
            var t2 = PumpWebSocketAsync(proxmoxWs, browserWs, ct);
            await Task.WhenAny(t1, t2);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VNC WebSocket proxy failed for VM {VmId} (PVE VMID {ProxmoxVmId})", vm.Id, vm.ProxmoxVmId);
            if (!HttpContext.Response.HasStarted)
                HttpContext.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
    }

    private static async Task PumpWebSocketAsync(WebSocket source, WebSocket destination, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        try
        {
            while (source.State == WebSocketState.Open && destination.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var result = await source.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await destination.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closed", ct);
                    break;
                }

                await destination.SendAsync(new ArraySegment<byte>(buffer, 0, result.Count), result.MessageType, result.EndOfMessage, ct);
            }
        }
        catch
        {
            // Connection closed by client or Proxmox
        }
    }
}
