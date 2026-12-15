using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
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

    public TemplatesController(EazyHostDbContext db, ITemplateSyncService templateSync)
    {
        _db = db;
        _templateSync = templateSync;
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
}
