using System.Security.Claims;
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

[Authorize]
public class MigrationsController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly IVmMigrationService _migrations;
    private readonly IHyperVService _hyperV;

    public MigrationsController(EazyHostDbContext db, IVmMigrationService migrations, IHyperVService hyperV)
    {
        _db = db;
        _migrations = migrations;
        _hyperV = hyperV;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private bool IsAdmin => User.IsInRole(DbSeeder.AdminRole);

    [HttpGet("/Migrations")]
    [Authorize(Roles = DbSeeder.AdminRole)]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var hyperVNodes = await _db.ProxmoxNodes
            .Include(n => n.ProxmoxCluster)
            .Where(n => n.IsActive && n.HypervisorType == HypervisorType.HyperV)
            .OrderBy(n => n.Name)
            .ToListAsync(ct);

        var proxmoxNodes = await _db.ProxmoxNodes
            .Include(n => n.ProxmoxCluster)
            .Where(n => n.IsActive && n.HypervisorType == HypervisorType.Proxmox)
            .OrderBy(n => n.Name)
            .ToListAsync(ct);

        var projects = await _db.Projects
            .Where(p => p.IsActive)
            .OrderBy(p => p.Name)
            .ToListAsync(ct);

        var jobs = await _migrations.GetJobsAsync(take: 80, ct: ct);

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("Settings", "/Clusters"),
            new("Migrations")
        };

        return View(new MigrationsDashboardViewModel
        {
            HyperVNodes = hyperVNodes,
            ProxmoxNodes = proxmoxNodes,
            Projects = projects,
            Jobs = jobs
        });
    }

    [HttpGet("/Migrations/Api/Jobs")]
    public async Task<IActionResult> ApiJobs(Guid? sourceVmId = null, CancellationToken ct = default)
    {
        if (sourceVmId.HasValue)
        {
            if (!IsAdmin && !await CanViewVmAsync(sourceVmId.Value, ct))
                return Forbid();
            var vmJobs = await _migrations.GetJobsAsync(sourceVmId, take: 20, ct);
            return Json(vmJobs.Select(MapJobSummary));
        }

        if (!IsAdmin) return Forbid();
        var allJobs = await _migrations.GetJobsAsync(take: 80, ct: ct);
        return Json(allJobs.Select(MapJobSummary));
    }

    [HttpGet("/Migrations/Api/Jobs/{id:guid}")]
    public async Task<IActionResult> ApiJobDetails(Guid id, CancellationToken ct = default)
    {
        var job = await _migrations.GetJobAsync(id, ct);
        if (job == null) return NotFound();

        if (!IsAdmin && job.TriggeredByUserId != UserId &&
            (!job.SourceVirtualMachineId.HasValue || !await CanViewVmAsync(job.SourceVirtualMachineId.Value, ct)))
        {
            return Forbid();
        }

        return Json(new
        {
            job.Id,
            status = job.Status.ToString(),
            stage = job.Stage.ToString(),
            job.StatusMessage,
            job.ProgressPercent,
            job.CurrentDiskIndex,
            job.TotalDiskCount,
            job.BytesTransferred,
            job.TotalBytes,
            job.TransferRateMbps,
            job.TargetProxmoxVmId,
            job.TargetVirtualMachineId,
            job.ErrorMessage,
            logOutput = job.LogOutput ?? string.Empty,
            job.CancelRequested
        });
    }

    [HttpGet("/Migrations/Api/HyperV/{nodeId:guid}/Vms")]
    [Authorize(Roles = DbSeeder.AdminRole)]
    public async Task<IActionResult> ApiHyperVVms(Guid nodeId, CancellationToken ct = default)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(
            n => n.Id == nodeId && n.IsActive && n.HypervisorType == HypervisorType.HyperV, ct);
        if (node == null) return NotFound(new { error = "Hyper-V host not found." });

        try
        {
            var vms = await _hyperV.ListClusterVmsAsync(node, ct);
            var importedMap = await _db.VirtualMachines
                .Where(v => v.ProxmoxNodeId == nodeId && v.ExternalVmId != null && v.Status != VmStatus.Deleted)
                .ToDictionaryAsync(v => v.ExternalVmId!, v => v.Id, StringComparer.OrdinalIgnoreCase, ct);

            var activeMigrationIds = await _db.VmMigrationJobs
                .Where(j => j.SourceNodeId == nodeId && (j.Status == VmMigrationStatus.Queued || j.Status == VmMigrationStatus.Running))
                .Select(j => j.SourceExternalVmId)
                .ToHashSetAsync(StringComparer.OrdinalIgnoreCase, ct);

            return Json(vms.OrderBy(v => v.Name).Select(v => new
            {
                externalVmId = v.ExternalVmId ?? string.Empty,
                name = v.Name,
                status = v.Status,
                cpuCores = v.MaxCpu,
                memoryMb = (int)Math.Max(256, v.MaxMemBytes / (1024 * 1024)),
                existingVmId = v.ExternalVmId != null && importedMap.TryGetValue(v.ExternalVmId, out var vid) ? vid : (Guid?)null,
                hasActiveJob = v.ExternalVmId != null && activeMigrationIds.Contains(v.ExternalVmId)
            }));
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("/Migrations/Api/Inspect")]
    public async Task<IActionResult> ApiInspect(Guid sourceNodeId, string externalVmId, Guid? sourceVmId = null, CancellationToken ct = default)
    {
        if (!IsAdmin)
        {
            if (!sourceVmId.HasValue || !await CanViewVmAsync(sourceVmId.Value, ct))
                return Forbid();
        }

        var result = await _migrations.InspectHyperVVmAsync(sourceNodeId, externalVmId, ct);
        if (!result.Success) return BadRequest(new { error = result.Error });
        return Json(result.Data);
    }

    [HttpGet("/Migrations/Api/TestProxmoxSsh")]
    public async Task<IActionResult> ApiTestProxmoxSsh(Guid targetNodeId, string? stagingPath = null, CancellationToken ct = default)
    {
        var result = await _migrations.TestProxmoxSshAsync(targetNodeId, stagingPath, ct);
        if (!result.Success) return BadRequest(new { connected = false, errorMessage = result.Error });
        return Json(result.Data);
    }

    [HttpPost("/Migrations/QueueSingle")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> QueueSingle(CreateVmMigrationRequest request, string? returnUrl = null, CancellationToken ct = default)
    {
        var result = await _migrations.QueueSingleMigrationAsync(UserId, IsAdmin, request, ct);
        if (result.Success && result.Data != null)
            TempData["Success"] = $"Queued cold copy of '{result.Data.SourceVmName}' to Proxmox as '{result.Data.TargetVmName}'.";
        else
            TempData["Error"] = result.Error ?? "Failed to queue Hyper-V → Proxmox copy.";

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl);

        if (request.SourceVirtualMachineId.HasValue)
            return Redirect($"/Vms/{request.SourceVirtualMachineId.Value}");

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/Migrations/QueueBatch")]
    [Authorize(Roles = DbSeeder.AdminRole)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> QueueBatch([FromBody] BatchCreateVmMigrationRequest request, CancellationToken ct = default)
    {
        var result = await _migrations.QueueBatchMigrationAsync(UserId, request, ct);
        if (!result.Success)
            return BadRequest(new { success = false, error = result.Error });

        return Json(new
        {
            success = true,
            count = result.Data!.Count,
            message = $"Queued {result.Data.Count} Hyper-V VM(s) for sequential copy to Proxmox."
        });
    }

    [HttpPost("/Migrations/{id:guid}/Cancel")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(Guid id, string? returnUrl = null, CancellationToken ct = default)
    {
        var result = await _migrations.CancelJobAsync(id, UserId, IsAdmin, ct);
        if (Request.Headers["X-Requested-With"] == "fetch")
            return result.Success ? Json(new { success = true }) : BadRequest(new { success = false, error = result.Error });

        if (result.Success) TempData["Success"] = "Migration cancellation requested.";
        else TempData["Error"] = result.Error;

        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Index));
    }

    [HttpPost("/Migrations/{id:guid}/Retry")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Retry(Guid id, string? returnUrl = null, CancellationToken ct = default)
    {
        var result = await _migrations.RetryJobAsync(id, UserId, IsAdmin, ct);
        if (Request.Headers["X-Requested-With"] == "fetch")
            return result.Success ? Json(new { success = true, jobId = result.Data?.Id }) : BadRequest(new { success = false, error = result.Error });

        if (result.Success) TempData["Success"] = "Migration job re-queued.";
        else TempData["Error"] = result.Error;

        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Index));
    }

    private Task<bool> CanViewVmAsync(Guid vmId, CancellationToken ct) =>
        _db.VirtualMachines.AnyAsync(v =>
            v.Id == vmId && v.Status != VmStatus.Deleted && (
                v.UserId == UserId ||
                v.Shares.Any(s => s.SharedWithUserId == UserId) ||
                (v.ProjectId != null && v.Project!.Members.Any(m => m.UserId == UserId))), ct);

    private static object MapJobSummary(VmMigrationJob j) => new
    {
        id = j.Id,
        sourceNodeName = j.SourceNode?.Name ?? "Hyper-V",
        sourceVmId = j.SourceVirtualMachineId,
        sourceVmName = j.SourceVmName,
        sourceGeneration = j.SourceGeneration,
        targetNodeName = j.TargetNode?.Name ?? "Proxmox",
        targetNodeHost = j.TargetNode?.NodeName ?? "",
        targetVmId = j.TargetVirtualMachineId,
        targetProxmoxVmId = j.TargetProxmoxVmId,
        targetVmName = j.TargetVmName,
        targetStorage = j.TargetStorage,
        targetBridge = j.TargetBridge,
        targetVlanTag = j.TargetVlanTag,
        guestProfile = j.GuestProfile.ToString(),
        status = j.Status.ToString(),
        stage = j.Stage.ToString(),
        statusMessage = j.StatusMessage ?? string.Empty,
        progressPercent = j.ProgressPercent,
        currentDiskIndex = j.CurrentDiskIndex,
        totalDiskCount = j.TotalDiskCount,
        bytesTransferred = j.BytesTransferred,
        totalBytes = j.TotalBytes,
        transferRateMbps = j.TransferRateMbps,
        cancelRequested = j.CancelRequested,
        errorMessage = j.ErrorMessage,
        triggeredBy = j.TriggeredByUser?.FullName ?? "System",
        createdAt = j.CreatedAt,
        startedAt = j.StartedAt,
        completedAt = j.CompletedAt
    };
}

public class MigrationsDashboardViewModel
{
    public List<ProxmoxNode> HyperVNodes { get; set; } = new();
    public List<ProxmoxNode> ProxmoxNodes { get; set; } = new();
    public List<Project> Projects { get; set; } = new();
    public List<VmMigrationJob> Jobs { get; set; } = new();
}
