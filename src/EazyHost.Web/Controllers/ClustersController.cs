using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
public class ClustersController : Controller
{
    private readonly EazyHostDbContext _db;

    public ClustersController(EazyHostDbContext db)
    {
        _db = db;
    }

    [HttpGet("/Clusters")]
    [HttpGet("/Admin/Clusters")]
    public async Task<IActionResult> Clusters()
    {
        var clusters = await _db.ProxmoxClusters
            .Include(c => c.Nodes).ThenInclude(n => n.VirtualMachines)
            .Include(c => c.OsTemplates)
            .OrderBy(c => c.Id)
            .ToListAsync();
        return View("~/Views/Admin/Clusters.cshtml", clusters);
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

        var totalIps = await _db.IpAddresses.CountAsync(ip =>
            ip.ProxmoxClusterId == id || (ip.ProxmoxNode != null && ip.ProxmoxNode.ProxmoxClusterId == id));
        var freeIps = await _db.IpAddresses.CountAsync(ip =>
            ip.VirtualMachineId == null && !ip.IsReserved &&
            (ip.ProxmoxClusterId == id || (ip.ProxmoxNode != null && ip.ProxmoxNode.ProxmoxClusterId == id)));

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("Clusters", "/Clusters"),
            new(cluster.Name)
        };

        return View("~/Views/Admin/ClusterDetails.cshtml", new AdminClusterDetailsViewModel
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
}
