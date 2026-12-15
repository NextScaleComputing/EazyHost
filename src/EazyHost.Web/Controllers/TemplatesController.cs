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
}
