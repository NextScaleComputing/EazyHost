using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
public class AdminController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly IHealthMonitorService _monitor;

    public AdminController(EazyHostDbContext db, IHealthMonitorService monitor)
    {
        _db = db;
        _monitor = monitor;
    }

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

        try
        {
            model.Monitoring = await _monitor.GetOverviewAsync(HttpContext.RequestAborted);
        }
        catch
        {
            model.Monitoring = null;
        }

        return View(model);
    }
}
