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
public class StorageController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly IStorageNasService _nasService;

    public StorageController(EazyHostDbContext db, IStorageNasService nasService)
    {
        _db = db;
        _nasService = nasService;
    }

    [HttpGet("/Storage")]
    public async Task<IActionResult> Index()
    {
        ViewData["Breadcrumbs"] = new List<BreadcrumbItem> { new("Storage (NAS)") };
        var list = await _db.StorageNasAppliances
            .Include(s => s.ClusterLinks).ThenInclude(l => l.ProxmoxCluster)
            .OrderBy(s => s.Id)
            .ToListAsync();
        return View(list);
    }

    [HttpGet("/Storage/{id:guid}")]
    public async Task<IActionResult> Details(Guid id)
    {
        var nas = await _db.StorageNasAppliances
            .Include(s => s.ClusterLinks).ThenInclude(l => l.ProxmoxCluster)
            .FirstOrDefaultAsync(s => s.Id == id);
        if (nas == null) return NotFound();

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("Storage (NAS)", "/Storage"),
            new(nas.Name)
        };

        var telemetry = await _nasService.GetTelemetryAsync(nas);
        var clusters = await _db.ProxmoxClusters.Where(c => c.IsActive).OrderBy(c => c.Id).ToListAsync();

        return View(new AdminStorageDetailsViewModel
        {
            Nas = nas,
            Telemetry = telemetry,
            Clusters = clusters,
            ClusterLinks = nas.ClusterLinks.OrderBy(l => l.Id).ToList()
        });
    }

    [HttpGet("/Storage/{id:guid}/Test")]
    public async Task<IActionResult> Test(Guid id)
    {
        var nas = await _db.StorageNasAppliances.FindAsync(id);
        if (nas == null) return NotFound();

        var st = await _nasService.GetTelemetryAsync(nas);
        return Ok(new
        {
            st.IsOnline,
            st.Model,
            st.Version,
            poolCount = st.Pools.Count,
            shareCount = st.Shares.Count,
            st.TotalCapacityBytes,
            st.UsedCapacityBytes,
            st.ErrorMessage
        });
    }

    [HttpPost("/Storage/Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(StorageNas nas)
    {
        if (string.IsNullOrWhiteSpace(nas.Name) || string.IsNullOrWhiteSpace(nas.Host))
        {
            TempData["Error"] = "NAS Name and Host/IP are required.";
            return RedirectToAction(nameof(Index));
        }

        nas.Name = nas.Name.Trim();
        nas.Host = nas.Host.Trim();
        if (nas.Port <= 0) nas.Port = DefaultPortFor(nas.Vendor, nas.UseHttps);
        nas.IsActive = true;
        nas.CreatedAt = DateTime.UtcNow;

        _db.StorageNasAppliances.Add(nas);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Added {nas.Vendor} storage appliance '{nas.Name}'.";
        return RedirectToAction(nameof(Details), new { id = nas.Id });
    }

    [HttpPost("/Storage/Edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(Guid id, string name, NasVendorType vendor, string host, int port, bool useHttps, bool ignoreSslErrors, string? username, string? password, string? apiKey, string? location, string? description, string? returnUrl = null)
    {
        var nas = await _db.StorageNasAppliances.FindAsync(id);
        if (nas == null) return RedirectToAction(nameof(Index));

        if (!string.IsNullOrWhiteSpace(name)) nas.Name = name.Trim();
        nas.Vendor = vendor;
        if (!string.IsNullOrWhiteSpace(host)) nas.Host = host.Trim();
        if (port > 0) nas.Port = port;
        nas.UseHttps = useHttps;
        nas.IgnoreSslErrors = ignoreSslErrors;
        if (!string.IsNullOrWhiteSpace(username)) nas.Username = username.Trim();
        if (!string.IsNullOrWhiteSpace(password)) nas.Password = password;
        if (!string.IsNullOrWhiteSpace(apiKey)) nas.ApiKey = apiKey.Trim();
        nas.Location = location?.Trim();
        nas.Description = description?.Trim();

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Updated storage appliance '{nas.Name}'.";
        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Index));
    }

    [HttpPost("/Storage/Toggle")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Toggle(Guid id)
    {
        var nas = await _db.StorageNasAppliances.FindAsync(id);
        if (nas != null)
        {
            nas.IsActive = !nas.IsActive;
            await _db.SaveChangesAsync();
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/Storage/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id)
    {
        var nas = await _db.StorageNasAppliances.FindAsync(id);
        if (nas != null)
        {
            _db.StorageNasAppliances.Remove(nas);
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Removed storage appliance '{nas.Name}'.";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/Storage/LinkCluster")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LinkCluster(Guid storageNasId, Guid proxmoxClusterId, string storageName, StorageProtocol protocol, string exportPath, string? contentTypes, string? shareUsername, string? sharePassword, string? notes)
    {
        if (string.IsNullOrWhiteSpace(storageName) || string.IsNullOrWhiteSpace(exportPath))
        {
            TempData["Error"] = "Storage ID / Name and Export Path are required.";
            return RedirectToAction(nameof(Details), new { id = storageNasId });
        }

        var link = new ClusterStorageLink
        {
            StorageNasId = storageNasId,
            ProxmoxClusterId = proxmoxClusterId,
            StorageName = storageName.Trim(),
            Protocol = protocol,
            ExportPath = exportPath.Trim(),
            ContentTypes = string.IsNullOrWhiteSpace(contentTypes) ? "images,iso,vztmpl,backup" : contentTypes.Trim(),
            ShareUsername = shareUsername?.Trim(),
            SharePassword = string.IsNullOrWhiteSpace(sharePassword) ? null : sharePassword,
            Notes = notes?.Trim(),
            CreatedAt = DateTime.UtcNow
        };

        _db.ClusterStorageLinks.Add(link);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Linked storage '{link.StorageName}' to cluster.";
        return RedirectToAction(nameof(Details), new { id = storageNasId });
    }

    [HttpPost("/Storage/UnlinkCluster")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UnlinkCluster(Guid id, string? returnUrl = null)
    {
        var link = await _db.ClusterStorageLinks.FindAsync(id);
        var nasId = link?.StorageNasId;
        if (link != null)
        {
            _db.ClusterStorageLinks.Remove(link);
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Unlinked storage '{link.StorageName}'.";
        }
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl);
        return nasId.HasValue ? RedirectToAction(nameof(Details), new { id = nasId.Value }) : RedirectToAction(nameof(Index));
    }

    [HttpPost("/Storage/AttachProxmox")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AttachProxmox(Guid id, string? returnUrl = null)
    {
        var link = await _db.ClusterStorageLinks
            .Include(l => l.StorageNas)
            .Include(l => l.ProxmoxCluster).ThenInclude(c => c.Nodes)
            .FirstOrDefaultAsync(l => l.Id == id);
        if (link == null) return RedirectToAction(nameof(Index));

        var node = link.ProxmoxCluster.Nodes.FirstOrDefault(n => n.IsActive && n.HypervisorType == HypervisorType.Proxmox);
        if (node == null)
        {
            TempData["Error"] = $"No active Proxmox VE node found in cluster '{link.ProxmoxCluster.Name}'.";
            return RedirectBack(returnUrl, link.StorageNasId);
        }

        var result = await _nasService.AttachToProxmoxClusterAsync(link, node);
        if (result.Success)
        {
            link.IsMountedOnHypervisor = true;
            link.LastAttachedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Mounted '{link.StorageName}' ({link.Protocol}) on Proxmox cluster '{link.ProxmoxCluster.Name}'.";
        }
        else
        {
            TempData["Error"] = result.Error ?? "Failed to attach storage to Proxmox.";
        }

        return RedirectBack(returnUrl, link.StorageNasId);
    }

    private IActionResult RedirectBack(string? returnUrl, Guid nasId) =>
        !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Details), new { id = nasId });

    private static int DefaultPortFor(NasVendorType vendor, bool useHttps) => vendor switch
    {
        NasVendorType.Synology => useHttps ? 5001 : 5000,
        NasVendorType.Qnap => useHttps ? 443 : 8080,
        NasVendorType.Generic => 2049,
        _ => useHttps ? 443 : 80
    };
}
