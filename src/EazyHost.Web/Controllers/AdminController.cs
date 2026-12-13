using System.Security.Claims;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using EazyHost.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
public class AdminController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly IProxmoxService _proxmox;
    private readonly IHyperVService _hyperV;
    private readonly IIpamService _ipam;
    private readonly IVmService _vmService;
    private readonly ITenantContext _tenantContext;
    private readonly UserManager<ApplicationUser> _userManager;

    public AdminController(
        EazyHostDbContext db,
        IProxmoxService proxmox,
        IHyperVService hyperV,
        IIpamService ipam,
        IVmService vmService,
        ITenantContext tenantContext,
        UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _proxmox = proxmox;
        _hyperV = hyperV;
        _ipam = ipam;
        _vmService = vmService;
        _tenantContext = tenantContext;
        _userManager = userManager;
    }

    private async Task<int> GetActiveClusterIdAsync() => (await _tenantContext.GetActiveClusterAsync(User))?.Id ?? 0;

    public async Task<IActionResult> Index()
    {
        var clusterId = await GetActiveClusterIdAsync();

        var model = new AdminDashboardViewModel
        {
            TotalUsers = await _db.ClusterUserAccesses.CountAsync(a => a.ProxmoxClusterId == clusterId),
            ActiveVms = await _db.VirtualMachines.CountAsync(v => v.Status != VmStatus.Deleted && v.ProxmoxNode.ProxmoxClusterId == clusterId),
            ActiveNodes = await _db.ProxmoxNodes.CountAsync(n => n.IsActive && n.ProxmoxClusterId == clusterId),
            TotalIps = await _db.IpAddresses.CountAsync(ip => ip.ProxmoxNode.ProxmoxClusterId == clusterId),
            FreeIps = await _db.IpAddresses.CountAsync(ip => ip.ProxmoxNode.ProxmoxClusterId == clusterId && ip.VirtualMachineId == null && !ip.IsReserved),
            QueuedJobs = await _db.ProvisioningJobs.CountAsync(j =>
                j.VirtualMachine.ProxmoxNode.ProxmoxClusterId == clusterId &&
                (j.Status == ProvisioningJobStatus.Queued || j.Status == ProvisioningJobStatus.Running)),
            RecentJobs = await _db.ProvisioningJobs
                .Include(j => j.VirtualMachine).ThenInclude(v => v.ProxmoxNode)
                .Where(j => j.VirtualMachine.ProxmoxNode.ProxmoxClusterId == clusterId)
                .OrderByDescending(j => j.CreatedAt)
                .Take(15)
                .ToListAsync()
        };
        return View(model);
    }

    // --- PROXMOX CLUSTERS (TENANTS) ---
    public async Task<IActionResult> Clusters()
    {
        var clusters = await _db.ProxmoxClusters
            .Include(c => c.Nodes).ThenInclude(n => n.VirtualMachines)
            .Include(c => c.UserAccesses)
            .OrderBy(c => c.Id)
            .ToListAsync();
        return View(clusters);
    }

    [HttpPost]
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

        _tenantContext.SetActiveClusterCookie(cluster.Id);
        TempData["Success"] = $"Created {hypervisorType} cluster tenant '{cluster.Name}' and switched to its workspace.";
        return RedirectToAction(nameof(Clusters));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditCluster(int id, string name, string slug, HypervisorType hypervisorType, string? location, string? description)
    {
        var cluster = await _db.ProxmoxClusters.FindAsync(id);
        if (cluster == null) return RedirectToAction(nameof(Clusters));

        if (!string.IsNullOrWhiteSpace(name)) cluster.Name = name.Trim();
        if (!string.IsNullOrWhiteSpace(slug))
        {
            var normalizedSlug = slug.Trim().ToLowerInvariant();
            var exists = await _db.ProxmoxClusters.AnyAsync(c => c.Slug == normalizedSlug && c.Id != id);
            if (exists)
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
        return RedirectToAction(nameof(Clusters));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleCluster(int id)
    {
        var cluster = await _db.ProxmoxClusters.FindAsync(id);
        if (cluster != null)
        {
            cluster.IsActive = !cluster.IsActive;
            await _db.SaveChangesAsync();
        }
        return RedirectToAction(nameof(Clusters));
    }

    // --- PROXMOX NODES (SCOPED TO ACTIVE CLUSTER) ---
    public async Task<IActionResult> Nodes()
    {
        var clusterId = await GetActiveClusterIdAsync();
        var nodes = await _db.ProxmoxNodes
            .Include(n => n.VirtualMachines)
            .Include(n => n.IpAddresses)
            .Where(n => n.ProxmoxClusterId == clusterId)
            .OrderBy(n => n.Id)
            .ToListAsync();
        return View(nodes);
    }

    public async Task<IActionResult> NodeDetails(int id)
    {
        var clusterId = await GetActiveClusterIdAsync();
        var node = await _db.ProxmoxNodes
            .Include(n => n.IpAddresses)
            .FirstOrDefaultAsync(n => n.Id == id && n.ProxmoxClusterId == clusterId);
        if (node == null) return NotFound();

        var liveStatus = node.HypervisorType == HypervisorType.HyperV
            ? await _hyperV.TestConnectionAsync(node)
            : await _proxmox.TestConnectionAsync(node);
        var vms = await _db.VirtualMachines
            .Include(v => v.User)
            .Include(v => v.VmPlan)
            .Include(v => v.AssignedIp)
            .Include(v => v.Shares)
            .Where(v => v.ProxmoxNodeId == id && v.Status != VmStatus.Deleted)
            .OrderBy(v => v.ProxmoxVmId)
            .ToListAsync();

        var model = new AdminNodeDetailsViewModel
        {
            Node = node,
            LiveStatus = liveStatus,
            Vms = vms,
            TotalIpCount = node.IpAddresses.Count,
            FreeIpCount = node.IpAddresses.Count(ip => ip.VirtualMachineId == null && !ip.IsReserved)
        };
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddNode(ProxmoxNode node)
    {
        var activeCluster = await _tenantContext.GetActiveClusterAsync(User);
        if (activeCluster == null)
        {
            TempData["Error"] = "Create or select a cluster first.";
            return RedirectToAction(nameof(Clusters));
        }

        if (string.IsNullOrWhiteSpace(node.Name) || string.IsNullOrWhiteSpace(node.Host) || string.IsNullOrWhiteSpace(node.NodeName))
        {
            TempData["Error"] = "Name, Host, and Node Name are required.";
            return RedirectToAction(nameof(Nodes));
        }

        node.ProxmoxClusterId = activeCluster.Id;
        node.HypervisorType = activeCluster.HypervisorType;
        if (node.HypervisorType == HypervisorType.HyperV && node.Port == 8006)
            node.Port = 8443;
        node.CreatedAt = DateTime.UtcNow;
        node.IsActive = true;
        _db.ProxmoxNodes.Add(node);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Added {node.HypervisorType} node '{node.Name}' ({node.Host}) to the active cluster.";
        return RedirectToAction(nameof(Nodes));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditNode(int id, string name, string host, int port, string nodeName, string storagePool, string bridgeName, string? username, string? password, string? apiTokenId, string? apiTokenSecret)
    {
        var clusterId = await GetActiveClusterIdAsync();
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.ProxmoxClusterId == clusterId);
        if (node == null) return RedirectToAction(nameof(Nodes));

        if (!string.IsNullOrWhiteSpace(name)) node.Name = name.Trim();
        if (!string.IsNullOrWhiteSpace(host)) node.Host = host.Trim();
        if (port > 0) node.Port = port;
        if (!string.IsNullOrWhiteSpace(nodeName)) node.NodeName = nodeName.Trim();
        if (!string.IsNullOrWhiteSpace(storagePool)) node.StoragePool = storagePool.Trim();
        if (!string.IsNullOrWhiteSpace(bridgeName)) node.BridgeName = bridgeName.Trim();
        if (!string.IsNullOrWhiteSpace(username)) node.Username = username.Trim();
        if (!string.IsNullOrWhiteSpace(password)) node.Password = password;
        if (!string.IsNullOrWhiteSpace(apiTokenId)) node.ApiTokenId = apiTokenId.Trim();
        if (!string.IsNullOrWhiteSpace(apiTokenSecret)) node.ApiTokenSecret = apiTokenSecret.Trim();

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Updated node '{node.Name}'.";
        return RedirectToAction(nameof(Nodes));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleNode(int id)
    {
        var clusterId = await GetActiveClusterIdAsync();
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.ProxmoxClusterId == clusterId);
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
        var clusterId = await GetActiveClusterIdAsync();
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == id && n.ProxmoxClusterId == clusterId);
        if (node == null) return NotFound(new { isOnline = false, errorMessage = "Node not found in active cluster." });

        var status = node.HypervisorType == HypervisorType.HyperV
            ? await _hyperV.TestConnectionAsync(node)
            : await _proxmox.TestConnectionAsync(node);
        return Json(status);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ImportProxmoxVms()
    {
        var clusterId = await GetActiveClusterIdAsync();
        var adminUserId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var res = await _vmService.ImportExistingVmsFromProxmoxAsync(adminUserId, clusterId);
        if (res.Success)
            TempData["Success"] = $"Imported {res.Data} existing VM(s) from this cluster under the Administrator account.";
        else
            TempData["Error"] = res.Error;

        return RedirectToAction(nameof(Nodes));
    }

    // --- IP POOL (IPAM - SCOPED TO ACTIVE CLUSTER) ---
    public async Task<IActionResult> IpPool(int? nodeId = null)
    {
        var clusterId = await GetActiveClusterIdAsync();
        var nodes = await _db.ProxmoxNodes
            .Where(n => n.ProxmoxClusterId == clusterId)
            .OrderBy(n => n.Id)
            .ToListAsync();

        var query = _db.IpAddresses
            .Include(ip => ip.ProxmoxNode)
            .Include(ip => ip.VirtualMachine)
            .Where(ip => ip.ProxmoxNode.ProxmoxClusterId == clusterId);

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
        var clusterId = await GetActiveClusterIdAsync();
        var validNode = await _db.ProxmoxNodes.AnyAsync(n => n.Id == proxmoxNodeId && n.ProxmoxClusterId == clusterId);
        if (!validNode)
        {
            TempData["Error"] = "Selected node does not belong to the active cluster.";
            return RedirectToAction(nameof(IpPool));
        }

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
        var clusterId = await GetActiveClusterIdAsync();
        var ip = await _db.IpAddresses
            .Include(x => x.ProxmoxNode)
            .FirstOrDefaultAsync(x => x.Id == id && x.ProxmoxNode.ProxmoxClusterId == clusterId);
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

    // --- VM SIZE PROFILES (PROVIDER-WIDE) ---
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
            TempData["Error"] = "Profile Name and Slug are required.";
            return RedirectToAction(nameof(Plans));
        }

        plan.Slug = plan.Slug.Trim().ToLowerInvariant();
        plan.MonthlyPrice = 0m;
        plan.IsActive = true;
        _db.VmPlans.Add(plan);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Created VM profile '{plan.Name}'.";
        return RedirectToAction(nameof(Plans));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditPlan(int id, string name, string slug, int cpuCores, int memoryMb, int diskGb, string? description)
    {
        var plan = await _db.VmPlans.FindAsync(id);
        if (plan == null) return RedirectToAction(nameof(Plans));

        if (!string.IsNullOrWhiteSpace(name)) plan.Name = name.Trim();
        if (!string.IsNullOrWhiteSpace(slug)) plan.Slug = slug.Trim().ToLowerInvariant();
        if (cpuCores > 0) plan.CpuCores = cpuCores;
        if (memoryMb >= 512) plan.MemoryMb = memoryMb;
        if (diskGb >= 10) plan.DiskGb = diskGb;
        plan.Description = description?.Trim() ?? string.Empty;

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Updated VM profile '{plan.Name}'.";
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

    // --- OS TEMPLATES (SCOPED TO ACTIVE CLUSTER) ---
    public async Task<IActionResult> Templates()
    {
        var clusterId = await GetActiveClusterIdAsync();
        var templates = await _db.OsTemplates
            .Where(t => t.ProxmoxClusterId == clusterId)
            .OrderBy(t => t.SortOrder)
            .ThenBy(t => t.Id)
            .ToListAsync();
        return View(templates);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateTemplate(OsTemplate template)
    {
        var clusterId = await GetActiveClusterIdAsync();
        if (clusterId == 0)
        {
            TempData["Error"] = "Select an active cluster first.";
            return RedirectToAction(nameof(Clusters));
        }

        if (string.IsNullOrWhiteSpace(template.Name) || string.IsNullOrWhiteSpace(template.Slug))
        {
            TempData["Error"] = "Template Name and Slug are required.";
            return RedirectToAction(nameof(Templates));
        }

        template.ProxmoxClusterId = clusterId;
        template.Slug = template.Slug.Trim().ToLowerInvariant();
        template.IsActive = true;
        _db.OsTemplates.Add(template);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Created OS template '{template.Name}' (VMID {template.ProxmoxTemplateVmId}) in the active cluster.";
        return RedirectToAction(nameof(Templates));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditTemplate(int id, string name, string slug, int proxmoxTemplateVmId, string? templatePath, string defaultUsername, string? description)
    {
        var clusterId = await GetActiveClusterIdAsync();
        var tpl = await _db.OsTemplates.FirstOrDefaultAsync(t => t.Id == id && t.ProxmoxClusterId == clusterId);
        if (tpl == null) return RedirectToAction(nameof(Templates));

        if (!string.IsNullOrWhiteSpace(name)) tpl.Name = name.Trim();
        if (!string.IsNullOrWhiteSpace(slug)) tpl.Slug = slug.Trim().ToLowerInvariant();
        if (proxmoxTemplateVmId > 0) tpl.ProxmoxTemplateVmId = proxmoxTemplateVmId;
        if (templatePath != null) tpl.TemplatePath = templatePath.Trim();
        if (!string.IsNullOrWhiteSpace(defaultUsername)) tpl.DefaultUsername = defaultUsername.Trim();
        tpl.Description = description?.Trim() ?? string.Empty;

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Updated OS template '{tpl.Name}'.";
        return RedirectToAction(nameof(Templates));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleTemplate(int id)
    {
        var clusterId = await GetActiveClusterIdAsync();
        var tpl = await _db.OsTemplates.FirstOrDefaultAsync(t => t.Id == id && t.ProxmoxClusterId == clusterId);
        if (tpl != null)
        {
            tpl.IsActive = !tpl.IsActive;
            await _db.SaveChangesAsync();
        }
        return RedirectToAction(nameof(Templates));
    }

    // --- ENTERPRISE USERS (TENANT ACCESS SCOPED TO ACTIVE CLUSTER) ---
    public async Task<IActionResult> Users()
    {
        var clusterId = await GetActiveClusterIdAsync();
        var memberIds = await _db.ClusterUserAccesses
            .Where(a => a.ProxmoxClusterId == clusterId)
            .Select(a => a.UserId)
            .ToHashSetAsync();

        var users = await _db.Users
            .Include(u => u.VirtualMachines).ThenInclude(v => v.ProxmoxNode)
            .OrderByDescending(u => u.CreatedAt)
            .ToListAsync();

        var rows = new List<AdminUserRow>();
        foreach (var u in users)
        {
            var roles = await _userManager.GetRolesAsync(u);
            var isAdmin = roles.Contains(DbSeeder.AdminRole);
            rows.Add(new AdminUserRow
            {
                Id = u.Id,
                Email = u.Email ?? string.Empty,
                FullName = u.FullName,
                Role = isAdmin ? "Admin" : "User",
                VmCount = u.VirtualMachines.Count(v => v.Status != VmStatus.Deleted && v.ProxmoxNode.ProxmoxClusterId == clusterId),
                HasActiveClusterAccess = isAdmin || memberIds.Contains(u.Id),
                CreatedAt = u.CreatedAt
            });
        }

        return View(rows);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateUser(string fullName, string email, string password, string role)
    {
        if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            TempData["Error"] = "Full name, email, and password are required.";
            return RedirectToAction(nameof(Users));
        }

        var user = new ApplicationUser
        {
            UserName = email.Trim(),
            Email = email.Trim(),
            FullName = fullName.Trim(),
            EmailConfirmed = true
        };

        var result = await _userManager.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            TempData["Error"] = string.Join(" ", result.Errors.Select(e => e.Description));
            return RedirectToAction(nameof(Users));
        }

        var assignedRole = role == DbSeeder.AdminRole ? DbSeeder.AdminRole : DbSeeder.CustomerRole;
        await _userManager.AddToRoleAsync(user, assignedRole);

        var clusterId = await GetActiveClusterIdAsync();
        if (clusterId > 0)
        {
            _db.ClusterUserAccesses.Add(new ClusterUserAccess
            {
                ProxmoxClusterId = clusterId,
                UserId = user.Id,
                CreatedAt = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();
        }

        TempData["Success"] = $"Created enterprise user '{user.FullName}' ({user.Email}) with access to the active cluster.";
        return RedirectToAction(nameof(Users));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditUser(string id, string fullName, string email, string role, string? newPassword)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user == null) return RedirectToAction(nameof(Users));

        if (!string.IsNullOrWhiteSpace(fullName)) user.FullName = fullName.Trim();
        if (!string.IsNullOrWhiteSpace(email))
        {
            user.Email = email.Trim();
            user.UserName = email.Trim();
        }

        var updateRes = await _userManager.UpdateAsync(user);
        if (!updateRes.Succeeded)
        {
            TempData["Error"] = string.Join(" ", updateRes.Errors.Select(e => e.Description));
            return RedirectToAction(nameof(Users));
        }

        var targetRole = role == DbSeeder.AdminRole ? DbSeeder.AdminRole : DbSeeder.CustomerRole;
        var currentRoles = await _userManager.GetRolesAsync(user);
        if (!currentRoles.Contains(targetRole))
        {
            await _userManager.RemoveFromRolesAsync(user, currentRoles);
            await _userManager.AddToRoleAsync(user, targetRole);
        }

        if (!string.IsNullOrWhiteSpace(newPassword))
        {
            var token = await _userManager.GeneratePasswordResetTokenAsync(user);
            var passRes = await _userManager.ResetPasswordAsync(user, token, newPassword);
            if (!passRes.Succeeded)
            {
                TempData["Error"] = string.Join(" ", passRes.Errors.Select(e => e.Description));
                return RedirectToAction(nameof(Users));
            }
        }

        TempData["Success"] = $"Updated user '{user.FullName}'.";
        return RedirectToAction(nameof(Users));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleUserClusterAccess(string userId)
    {
        var clusterId = await GetActiveClusterIdAsync();
        if (clusterId == 0 || string.IsNullOrWhiteSpace(userId)) return RedirectToAction(nameof(Users));

        var existing = await _db.ClusterUserAccesses
            .FirstOrDefaultAsync(a => a.ProxmoxClusterId == clusterId && a.UserId == userId);

        if (existing != null)
        {
            _db.ClusterUserAccesses.Remove(existing);
            TempData["Success"] = "Revoked user access to the active cluster tenant.";
        }
        else
        {
            _db.ClusterUserAccesses.Add(new ClusterUserAccess
            {
                ProxmoxClusterId = clusterId,
                UserId = userId,
                CreatedAt = DateTime.UtcNow
            });
            TempData["Success"] = "Granted user access to the active cluster tenant.";
        }

        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Users));
    }
}
