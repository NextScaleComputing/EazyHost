using System.Security.Claims;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EazyHost.Web.Controllers;

[Authorize]
[Route("Alerts")]
public class AlertsController : Controller
{
    private readonly IHealthMonitorService _monitor;

    public AlertsController(IHealthMonitorService monitor)
    {
        _monitor = monitor;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] string filter = "active", CancellationToken ct = default)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var isAdmin = User.IsInRole(DbSeeder.AdminRole);

        var allIncidents = await _monitor.GetIncidentsForUserAsync(userId, isAdmin, status: null, take: 200, ct);
        var normalizedFilter = (filter ?? "active").Trim().ToLowerInvariant();

        var filtered = normalizedFilter switch
        {
            "open" => allIncidents.Where(i => i.Status == AlertIncidentStatus.Open).ToList(),
            "acknowledged" => allIncidents.Where(i => i.Status == AlertIncidentStatus.Acknowledged).ToList(),
            "resolved" => allIncidents.Where(i => i.Status == AlertIncidentStatus.Resolved).ToList(),
            "all" => allIncidents,
            _ => allIncidents.Where(i => i.Status != AlertIncidentStatus.Resolved).ToList()
        };

        var nodes = isAdmin
            ? await _monitor.GetNodeHealthSummariesAsync(24, ct)
            : new List<Core.Models.NodeHealthSummaryDto>();

        var model = new AlertsIndexViewModel
        {
            IsAdmin = isAdmin,
            ActiveFilter = normalizedFilter,
            Incidents = filtered,
            Nodes = nodes,
            OpenCount = allIncidents.Count(i => i.Status == AlertIncidentStatus.Open),
            AcknowledgedCount = allIncidents.Count(i => i.Status == AlertIncidentStatus.Acknowledged),
            ResolvedCount = allIncidents.Count(i => i.Status == AlertIncidentStatus.Resolved)
        };

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem> { new("Alerts & Health") };
        return View(model);
    }

    [HttpPost("Acknowledge/{id:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Acknowledge(Guid id, [FromForm] string? filter, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var actor = User.Identity?.Name ?? "User";
        var isAdmin = User.IsInRole(DbSeeder.AdminRole);

        var result = await _monitor.AcknowledgeIncidentAsync(id, actor, userId, isAdmin, ct);
        if (result.Success)
            TempData["Success"] = "Incident acknowledged.";
        else
            TempData["Error"] = result.Error ?? "Unable to acknowledge incident.";

        return RedirectToAction(nameof(Index), new { filter = filter ?? "active" });
    }

    [HttpPost("Resolve/{id:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Resolve(Guid id, [FromForm] string? filter, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var actor = User.Identity?.Name ?? "User";
        var isAdmin = User.IsInRole(DbSeeder.AdminRole);

        var result = await _monitor.ResolveIncidentAsync(id, actor, userId, isAdmin, ct);
        if (result.Success)
            TempData["Success"] = "Incident resolved.";
        else
            TempData["Error"] = result.Error ?? "Unable to resolve incident.";

        return RedirectToAction(nameof(Index), new { filter = filter ?? "active" });
    }

    [HttpPost("MuteNode/{nodeId:guid}")]
    [Authorize(Roles = DbSeeder.AdminRole)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MuteNode(Guid nodeId, [FromForm] int hours, [FromForm] string? returnUrl, CancellationToken ct)
    {
        DateTime? mutedUntil = hours > 0 ? DateTime.UtcNow.AddHours(Math.Clamp(hours, 1, 168)) : null;
        var result = await _monitor.SetNodeMuteAsync(nodeId, mutedUntil, ct);
        if (result.Success)
            TempData["Success"] = mutedUntil.HasValue
                ? $"Node alerts muted for {hours}h (until {mutedUntil.Value:MMM dd HH:mm} UTC)."
                : "Node alerts unmuted.";
        else
            TempData["Error"] = result.Error ?? "Unable to update node mute state.";

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return Redirect(returnUrl);

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("MuteVm/{vmId:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MuteVm(Guid vmId, [FromForm] int hours, [FromForm] string? returnUrl, CancellationToken ct)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var isAdmin = User.IsInRole(DbSeeder.AdminRole);

        DateTime? mutedUntil = hours > 0 ? DateTime.UtcNow.AddHours(Math.Clamp(hours, 1, 168)) : null;
        var result = await _monitor.SetVmMuteAsync(vmId, mutedUntil, userId, isAdmin, ct);
        if (result.Success)
            TempData["Success"] = mutedUntil.HasValue
                ? $"VM alerts muted for {hours}h."
                : "VM alerts unmuted.";
        else
            TempData["Error"] = result.Error ?? "Unable to update VM mute state.";

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return Redirect(returnUrl);

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("PollNow")]
    [Authorize(Roles = DbSeeder.AdminRole)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PollNow(CancellationToken ct)
    {
        await _monitor.PollAllAsync(ct);
        TempData["Success"] = "Health check cycle completed across all active nodes.";
        return RedirectToAction(nameof(Index));
    }
}
