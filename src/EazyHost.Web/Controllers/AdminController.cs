using System.Security.Claims;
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
public class AdminController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly IProxmoxService _proxmox;
    private readonly IIpamService _ipam;
    private readonly IWalletService _wallet;
    private readonly IVmService _vmService;

    public AdminController(EazyHostDbContext db, IProxmoxService proxmox, IIpamService ipam, IWalletService wallet, IVmService vmService)
    {
        _db = db;
        _proxmox = proxmox;
        _ipam = ipam;
        _wallet = wallet;
        _vmService = vmService;
    }

    public async Task<IActionResult> Index()
    {
        var model = new AdminDashboardViewModel
        {
            TotalUsers = await _db.Users.CountAsync(),
            ActiveVms = await _db.VirtualMachines.CountAsync(v => v.Status != VmStatus.Deleted),
            ActiveNodes = await _db.ProxmoxNodes.CountAsync(n => n.IsActive),
            TotalIps = await _db.IpAddresses.CountAsync(),
            FreeIps = await _db.IpAddresses.CountAsync(ip => ip.VirtualMachineId == null && !ip.IsReserved),
            QueuedJobs = await _db.ProvisioningJobs.CountAsync(j => j.Status == ProvisioningJobStatus.Queued || j.Status == ProvisioningJobStatus.Running),
            RecentJobs = await _db.ProvisioningJobs
                .Include(j => j.VirtualMachine)
                .OrderByDescending(j => j.CreatedAt)
                .Take(15)
                .ToListAsync()
        };
        return View(model);
    }

    // --- PROXMOX NODES ---
    public async Task<IActionResult> Nodes()
    {
        var nodes = await _db.ProxmoxNodes
            .Include(n => n.VirtualMachines)
            .Include(n => n.IpAddresses)
            .OrderBy(n => n.Id)
            .ToListAsync();
        return View(nodes);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddNode(ProxmoxNode node)
    {
        if (string.IsNullOrWhiteSpace(node.Name) || string.IsNullOrWhiteSpace(node.Host) || string.IsNullOrWhiteSpace(node.NodeName))
        {
            TempData["Error"] = "Name, Host, and Proxmox Node Name are required.";
            return RedirectToAction(nameof(Nodes));
        }

        node.CreatedAt = DateTime.UtcNow;
        node.IsActive = true;
        _db.ProxmoxNodes.Add(node);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Added Proxmox node '{node.Name}' ({node.Host}).";
        return RedirectToAction(nameof(Nodes));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleNode(int id)
    {
        var node = await _db.ProxmoxNodes.FindAsync(id);
        if (node != null)
        {
            node.IsActive = !node.IsActive;
            await _db.SaveChangesAsync();
        }
        return RedirectToAction(nameof(Nodes));
    }

    [HttpGet]
    public async Task<IActionResult> TestNode(int id)
    {
        var node = await _db.ProxmoxNodes.FindAsync(id);
        if (node == null) return NotFound(new { isOnline = false, errorMessage = "Node not found." });

        var status = await _proxmox.TestConnectionAsync(node);
        return Json(status);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ImportProxmoxVms()
    {
        var adminUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var res = await _vmService.ImportExistingVmsFromProxmoxAsync(adminUserId);
        if (res.Success)
            TempData["Success"] = $"Imported {res.Data} existing VM(s) from Proxmox under the Administrator account.";
        else
            TempData["Error"] = res.Error;

        return RedirectToAction(nameof(Nodes));
    }

    // --- IP POOL (IPAM) ---
    public async Task<IActionResult> IpPool(int? nodeId = null)
    {
        var nodes = await _db.ProxmoxNodes.OrderBy(n => n.Id).ToListAsync();
        var query = _db.IpAddresses
            .Include(ip => ip.ProxmoxNode)
            .Include(ip => ip.VirtualMachine)
            .AsQueryable();

        if (nodeId.HasValue)
            query = query.Where(ip => ip.ProxmoxNodeId == nodeId.Value);

        var model = new AdminIpPoolViewModel
        {
            Nodes = nodes,
            SelectedNodeId = nodeId,
            IpAddresses = await query.OrderBy(ip => ip.ProxmoxNodeId).ThenBy(ip => ip.Id).ToListAsync()
        };
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BulkAddIps(int proxmoxNodeId, string startIp, string endIp, int cidrPrefix, string gateway)
    {
        try
        {
            var added = await _ipam.BulkAddIpRangeAsync(proxmoxNodeId, startIp, endIp, cidrPrefix, gateway);
            TempData["Success"] = $"Imported {added} new IP address(es) into the pool.";
        }
        catch (Exception ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToAction(nameof(IpPool), new { nodeId = proxmoxNodeId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteIp(int id)
    {
        var ip = await _db.IpAddresses.FindAsync(id);
        if (ip == null) return RedirectToAction(nameof(IpPool));

        if (ip.VirtualMachineId != null)
        {
            TempData["Error"] = $"Cannot delete {ip.Address} because it is currently assigned to a VM.";
            return RedirectToAction(nameof(IpPool));
        }

        _db.IpAddresses.Remove(ip);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Removed {ip.Address} from IP pool.";
        return RedirectToAction(nameof(IpPool));
    }

    // --- VM PLANS ---
    public async Task<IActionResult> Plans()
    {
        var plans = await _db.VmPlans.OrderBy(p => p.SortOrder).ThenBy(p => p.Id).ToListAsync();
        return View(plans);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreatePlan(VmPlan plan)
    {
        if (string.IsNullOrWhiteSpace(plan.Name) || string.IsNullOrWhiteSpace(plan.Slug))
        {
            TempData["Error"] = "Plan Name and Slug are required.";
            return RedirectToAction(nameof(Plans));
        }

        plan.Slug = plan.Slug.Trim().ToLowerInvariant();
        plan.IsActive = true;
        _db.VmPlans.Add(plan);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Created plan '{plan.Name}'.";
        return RedirectToAction(nameof(Plans));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TogglePlan(int id)
    {
        var plan = await _db.VmPlans.FindAsync(id);
        if (plan != null)
        {
            plan.IsActive = !plan.IsActive;
            await _db.SaveChangesAsync();
        }
        return RedirectToAction(nameof(Plans));
    }

    // --- OS TEMPLATES ---
    public async Task<IActionResult> Templates()
    {
        var templates = await _db.OsTemplates.OrderBy(t => t.SortOrder).ThenBy(t => t.Id).ToListAsync();
        return View(templates);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateTemplate(OsTemplate template)
    {
        if (string.IsNullOrWhiteSpace(template.Name) || string.IsNullOrWhiteSpace(template.Slug))
        {
            TempData["Error"] = "Template Name and Slug are required.";
            return RedirectToAction(nameof(Templates));
        }

        template.Slug = template.Slug.Trim().ToLowerInvariant();
        template.IsActive = true;
        _db.OsTemplates.Add(template);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Created OS template '{template.Name}' (VMID {template.ProxmoxTemplateVmId}).";
        return RedirectToAction(nameof(Templates));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleTemplate(int id)
    {
        var tpl = await _db.OsTemplates.FindAsync(id);
        if (tpl != null)
        {
            tpl.IsActive = !tpl.IsActive;
            await _db.SaveChangesAsync();
        }
        return RedirectToAction(nameof(Templates));
    }

    // --- USERS & WALLET ---
    public async Task<IActionResult> Users()
    {
        var users = await _db.Users
            .OrderByDescending(u => u.CreatedAt)
            .Select(u => new AdminUserRow
            {
                Id = u.Id,
                Email = u.Email ?? string.Empty,
                FullName = u.FullName,
                CreditBalance = u.CreditBalance,
                VmCount = u.VirtualMachines.Count(v => v.Status != VmStatus.Deleted),
                CreatedAt = u.CreatedAt
            })
            .ToListAsync();

        return View(users);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TopUpUser(string userId, decimal amount, string? note)
    {
        var res = await _wallet.CreditAsync(userId, amount, WalletTransactionType.AdminAdjustment, string.IsNullOrWhiteSpace(note) ? "Admin credit top-up" : note);
        if (res.Success)
            TempData["Success"] = $"Added ${amount:F2} to user wallet.";
        else
            TempData["Error"] = res.Error;

        return RedirectToAction(nameof(Users));
    }
}
