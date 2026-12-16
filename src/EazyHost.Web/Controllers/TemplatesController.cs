using System.Net.WebSockets;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Infrastructure.Services;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
public class TemplatesController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly ITemplateSyncService _templateSync;
    private readonly ITemplateBuilderService _builder;
    private readonly IProxmoxService _proxmox;
    private readonly ILogger<TemplatesController> _logger;

    public TemplatesController(
        EazyHostDbContext db,
        ITemplateSyncService templateSync,
        ITemplateBuilderService builder,
        IProxmoxService proxmox,
        ILogger<TemplatesController> logger)
    {
        _db = db;
        _templateSync = templateSync;
        _builder = builder;
        _proxmox = proxmox;
        _logger = logger;
    }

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
        return View("~/Views/Admin/Templates.cshtml", model);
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

        var slug = template.Slug.Trim().ToLowerInvariant();
        if (await _db.OsTemplates.AnyAsync(t => t.ProxmoxClusterId == template.ProxmoxClusterId && t.Slug == slug))
        {
            TempData["Error"] = $"A template with slug '{slug}' already exists in this cluster.";
            return RedirectToAction(nameof(Templates));
        }

        var now = DateTime.UtcNow;
        template.Name = template.Name.Trim();
        template.Slug = slug;
        template.Description = template.Description?.Trim() ?? string.Empty;
        template.TemplatePath = string.IsNullOrWhiteSpace(template.TemplatePath) ? null : template.TemplatePath.Trim();
        template.DefaultUsername = string.IsNullOrWhiteSpace(template.DefaultUsername)
            ? (template.OsFamily == OsFamily.Windows ? "Administrator" : "ubuntu")
            : template.DefaultUsername.Trim();
        template.IconKey = string.IsNullOrWhiteSpace(template.IconKey)
            ? (template.OsFamily == OsFamily.Windows ? "windows" : "linux")
            : template.IconKey.Trim().ToLowerInvariant();
        template.OsVersion = string.IsNullOrWhiteSpace(template.OsVersion) ? null : template.OsVersion.Trim();
        template.Edition = string.IsNullOrWhiteSpace(template.Edition) ? null : template.Edition.Trim();
        template.MinCpuCores = Math.Max(1, template.MinCpuCores);
        template.MinMemoryMb = Math.Max(128, template.MinMemoryMb);
        template.MinDiskGb = Math.Max(1, template.MinDiskGb);
        template.LicenseMonthlyPrice = Math.Max(0m, template.LicenseMonthlyPrice);
        template.IsActive = true;
        template.CreatedAt = now;
        template.UpdatedAt = now;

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
    public async Task<IActionResult> EditTemplate(
        Guid id,
        Guid? proxmoxClusterId,
        string name,
        string slug,
        int proxmoxTemplateVmId,
        string? templatePath,
        string defaultUsername,
        string? description,
        OsFamily osFamily = OsFamily.Linux,
        string? osVersion = null,
        string? edition = null,
        TemplateProvisioningMethod provisioningMethod = TemplateProvisioningMethod.CloudInit,
        int minCpuCores = 1,
        int minMemoryMb = 512,
        int minDiskGb = 10,
        decimal licenseMonthlyPrice = 0m,
        string? returnUrl = null)
    {
        var tpl = await _db.OsTemplates.FindAsync(id);
        if (tpl == null) return RedirectToAction(nameof(Templates));

        var targetClusterId = proxmoxClusterId ?? tpl.ProxmoxClusterId;
        var normalizedSlug = !string.IsNullOrWhiteSpace(slug) ? slug.Trim().ToLowerInvariant() : tpl.Slug;
        if (await _db.OsTemplates.AnyAsync(t => t.Id != id && t.ProxmoxClusterId == targetClusterId && t.Slug == normalizedSlug))
        {
            TempData["Error"] = $"A template with slug '{normalizedSlug}' already exists in this cluster.";
            return RedirectToAction(nameof(Templates));
        }

        if (proxmoxClusterId.HasValue) tpl.ProxmoxClusterId = proxmoxClusterId.Value;
        if (!string.IsNullOrWhiteSpace(name)) tpl.Name = name.Trim();
        tpl.Slug = normalizedSlug;
        if (proxmoxTemplateVmId >= 0) tpl.ProxmoxTemplateVmId = proxmoxTemplateVmId;
        if (templatePath != null) tpl.TemplatePath = string.IsNullOrWhiteSpace(templatePath) ? null : templatePath.Trim();
        if (!string.IsNullOrWhiteSpace(defaultUsername)) tpl.DefaultUsername = defaultUsername.Trim();
        tpl.Description = description?.Trim() ?? string.Empty;
        tpl.OsFamily = osFamily;
        tpl.OsVersion = string.IsNullOrWhiteSpace(osVersion) ? null : osVersion.Trim();
        tpl.Edition = string.IsNullOrWhiteSpace(edition) ? null : edition.Trim();
        tpl.ProvisioningMethod = provisioningMethod;
        tpl.MinCpuCores = Math.Max(1, minCpuCores);
        tpl.MinMemoryMb = Math.Max(128, minMemoryMb);
        tpl.MinDiskGb = Math.Max(1, minDiskGb);
        tpl.LicenseMonthlyPrice = Math.Max(0m, licenseMonthlyPrice);
        if (osFamily == OsFamily.Windows && tpl.IconKey == "linux")
            tpl.IconKey = "windows";
        tpl.UpdatedAt = DateTime.UtcNow;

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
            tpl.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
        }
        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Templates));
    }

    [HttpGet("/Templates/Builder/NodeResources")]
    public async Task<IActionResult> BuilderNodeResources(Guid nodeId, CancellationToken ct)
    {
        var res = await _builder.GetNodeResourcesAsync(nodeId, ct);
        return res.Success ? Ok(res.Data) : BadRequest(new { error = res.Error });
    }

    [HttpPost("/Templates/Builder/DownloadIso")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DownloadIso([FromForm] Guid nodeId, [FromForm] string storage, [FromForm] string url, [FromForm] string filename, CancellationToken ct)
    {
        var res = await _builder.StartIsoDownloadAsync(nodeId, storage, url, filename, ct);
        return res.Success ? Ok(new { upid = res.Data }) : BadRequest(new { error = res.Error });
    }

    [HttpPost("/Templates/Builder/DownloadVirtIo")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DownloadVirtIo([FromForm] Guid nodeId, [FromForm] string storage, CancellationToken ct)
    {
        var res = await _builder.StartVirtIoIsoDownloadAsync(nodeId, storage, ct);
        return res.Success ? Ok(new { upid = res.Data }) : BadRequest(new { error = res.Error });
    }

    [HttpGet("/Templates/Builder/TaskStatus")]
    public async Task<IActionResult> BuilderTaskStatus(Guid nodeId, string upid, CancellationToken ct)
    {
        var res = await _builder.GetTaskStatusAsync(nodeId, upid, ct);
        return res.Success ? Ok(res.Data) : BadRequest(new { error = res.Error });
    }

    [HttpPost("/Templates/Builder/Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateBuilderVm([FromForm] Guid nodeId, [FromForm] ProxmoxCreateBuilderVmRequest request, [FromForm] bool startImmediately = true, CancellationToken ct = default)
    {
        var res = await _builder.CreateBuilderVmAsync(nodeId, request, startImmediately, ct);
        return res.Success ? Ok(res.Data) : BadRequest(new { error = res.Error });
    }

    [HttpGet("/Templates/Builder/Active")]
    public async Task<IActionResult> ActiveBuilderVms(CancellationToken ct)
    {
        var res = await _builder.ListActiveBuilderVmsAsync(ct);
        return res.Success ? Ok(res.Data) : BadRequest(new { error = res.Error });
    }

    [HttpPost("/Templates/Builder/Power")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PowerBuilderVm([FromForm] Guid nodeId, [FromForm] int vmId, [FromForm] VmPowerAction action, CancellationToken ct)
    {
        var res = await _builder.PowerActionBuilderVmAsync(nodeId, vmId, action, ct);
        return res.Success ? Ok(new { ok = true }) : BadRequest(new { error = res.Error });
    }

    [HttpPost("/Templates/Builder/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteBuilderVm([FromForm] Guid nodeId, [FromForm] int vmId, CancellationToken ct)
    {
        var res = await _builder.DeleteBuilderVmAsync(nodeId, vmId, ct);
        return res.Success ? Ok(new { ok = true }) : BadRequest(new { error = res.Error });
    }

    [HttpPost("/Templates/Builder/Finalize")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> FinalizeBuilderVm(FinalizeBuilderVmRequest request, CancellationToken ct)
    {
        var res = await _builder.FinalizeBuilderVmAsync(request, ct);
        if (!res.Success)
            TempData["Error"] = res.Error!;
        else
            TempData["Success"] = $"Converted VMID {request.VmId} to OS template '{res.Data!.Name}'" +
                (request.QueueClusterSync ? " and queued cluster sync." : ".");

        return RedirectToAction(nameof(Templates));
    }

    [HttpGet("/Templates/Builder/Console")]
    public async Task<IActionResult> BuilderConsole(Guid nodeId, int vmId, string? name = null, CancellationToken ct = default)
    {
        if (vmId < TemplateBuilderService.BuilderVmIdMin || vmId > TemplateBuilderService.BuilderVmIdMax)
        {
            TempData["Error"] = $"Console is only allowed for template builder VMIDs ({TemplateBuilderService.BuilderVmIdMin}-{TemplateBuilderService.BuilderVmIdMax}).";
            return RedirectToAction(nameof(Templates));
        }

        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == nodeId && n.IsActive && n.HypervisorType == HypervisorType.Proxmox, ct);
        if (node == null)
        {
            TempData["Error"] = "Proxmox node not found.";
            return RedirectToAction(nameof(Templates));
        }

        try
        {
            var ticket = await _proxmox.CreateVncTicketAsync(node, vmId, ct);
            ViewBag.NodeId = node.Id;
            ViewBag.NodeName = node.NodeName;
            ViewBag.VmId = vmId;
            ViewBag.VmName = string.IsNullOrWhiteSpace(name) ? $"builder-{vmId}" : name;
            ViewBag.VncTicket = ticket.Ticket;
            ViewBag.VncPort = ticket.Port;
            return View("~/Views/Admin/BuilderConsole.cshtml");
        }
        catch (Exception ex)
        {
            TempData["Error"] = $"Failed to open builder console: {ex.Message}";
            return RedirectToAction(nameof(Templates));
        }
    }

    [HttpGet("/Templates/Builder/VncWebSocket")]
    public async Task BuilderVncWebSocket(Guid nodeId, int vmId, [FromQuery] string ticket, [FromQuery] int port)
    {
        if (!HttpContext.WebSockets.IsWebSocketRequest ||
            vmId < TemplateBuilderService.BuilderVmIdMin ||
            vmId > TemplateBuilderService.BuilderVmIdMax ||
            string.IsNullOrWhiteSpace(ticket) ||
            port <= 0)
        {
            HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == nodeId && n.IsActive && n.HypervisorType == HypervisorType.Proxmox, HttpContext.RequestAborted);
        if (node == null)
        {
            HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        try
        {
            using var proxmoxWs = await _proxmox.ConnectVncWebSocketAsync(
                node,
                vmId,
                new ProxmoxConsoleTicket { Ticket = ticket, Port = port },
                HttpContext.RequestAborted);

            var requestedProtocol = HttpContext.WebSockets.WebSocketRequestedProtocols.FirstOrDefault();
            using var browserWs = requestedProtocol != null
                ? await HttpContext.WebSockets.AcceptWebSocketAsync(requestedProtocol)
                : await HttpContext.WebSockets.AcceptWebSocketAsync();

            var ct = HttpContext.RequestAborted;
            await Task.WhenAny(
                PumpWebSocketAsync(browserWs, proxmoxWs, ct),
                PumpWebSocketAsync(proxmoxWs, browserWs, ct));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Builder VNC WebSocket proxy failed for node {NodeId} VMID {VmId}", nodeId, vmId);
            if (!HttpContext.Response.HasStarted)
                HttpContext.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
    }

    [HttpGet("/Templates/Import/Discover")]
    public async Task<IActionResult> DiscoverProxmoxTemplates(Guid clusterId, CancellationToken ct)
    {
        var res = await _builder.DiscoverProxmoxTemplatesAsync(clusterId, ct);
        return res.Success ? Ok(res.Data) : BadRequest(new { error = res.Error });
    }

    [HttpPost("/Templates/Import/Add")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ImportProxmoxTemplate([FromForm] ImportProxmoxTemplateRequest request, CancellationToken ct)
    {
        var res = await _builder.ImportProxmoxTemplateAsync(request, ct);
        return res.Success
            ? Ok(new { ok = true, id = res.Data!.Id, name = res.Data.Name })
            : BadRequest(new { error = res.Error });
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
