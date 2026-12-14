using System.Security.Claims;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize]
public class UsersController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public UsersController(EazyHostDbContext db, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _userManager = userManager;
    }

    [HttpGet("/Users/Search")]
    public async Task<IActionResult> Search(string? q = null, Guid? excludeProjectId = null, Guid? excludeVmId = null)
    {
        var excludedIds = new HashSet<string>(StringComparer.Ordinal);
        if (excludeProjectId.HasValue)
        {
            var memberIds = await _db.ProjectMembers
                .Where(m => m.ProjectId == excludeProjectId.Value)
                .Select(m => m.UserId)
                .ToListAsync();
            foreach (var uid in memberIds) excludedIds.Add(uid);
        }

        if (excludeVmId.HasValue)
        {
            var vmOwner = await _db.VirtualMachines
                .Where(v => v.Id == excludeVmId.Value)
                .Select(v => v.UserId)
                .FirstOrDefaultAsync();
            if (!string.IsNullOrEmpty(vmOwner)) excludedIds.Add(vmOwner);

            var sharedIds = await _db.VirtualMachineShares
                .Where(s => s.VirtualMachineId == excludeVmId.Value)
                .Select(s => s.SharedWithUserId)
                .ToListAsync();
            foreach (var uid in sharedIds) excludedIds.Add(uid);
        }

        var query = _db.Users.AsNoTracking().Where(u => u.Email != null);
        if (excludedIds.Count > 0)
            query = query.Where(u => !excludedIds.Contains(u.Id));

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(u =>
                (u.FullName != null && u.FullName.ToLower().Contains(term)) ||
                (u.Email != null && u.Email.ToLower().Contains(term)));
        }

        var users = await query
            .OrderBy(u => u.FullName)
            .ThenBy(u => u.Email)
            .Take(50)
            .Select(u => new
            {
                id = u.Id,
                fullName = string.IsNullOrWhiteSpace(u.FullName) ? u.Email! : u.FullName,
                email = u.Email!
            })
            .ToListAsync();

        return Json(users);
    }

    [HttpGet("/Users/{id}")]
    public async Task<IActionResult> Details(string id)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var isAdmin = User.IsInRole(DbSeeder.AdminRole);
        if (!isAdmin && !string.Equals(currentUserId, id, StringComparison.Ordinal))
            return Forbid();

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return NotFound();

        var roles = await _userManager.GetRolesAsync(user);
        var roleLabel = roles.Contains(DbSeeder.AdminRole) ? "Admin" : "User";

        var ownedVms = await _db.VirtualMachines
            .Include(v => v.VmPlan)
            .Include(v => v.OsTemplate)
            .Include(v => v.AssignedIp)
            .Include(v => v.ProxmoxNode).ThenInclude(n => n.ProxmoxCluster)
            .Where(v => v.UserId == id && v.Status != VmStatus.Deleted)
            .OrderByDescending(v => v.CreatedAt)
            .ToListAsync();

        var sharedVms = await _db.VirtualMachineShares
            .Include(s => s.VirtualMachine).ThenInclude(v => v.User)
            .Include(s => s.VirtualMachine).ThenInclude(v => v.VmPlan)
            .Include(s => s.VirtualMachine).ThenInclude(v => v.OsTemplate)
            .Include(s => s.VirtualMachine).ThenInclude(v => v.AssignedIp)
            .Include(s => s.VirtualMachine).ThenInclude(v => v.ProxmoxNode).ThenInclude(n => n.ProxmoxCluster)
            .Where(s => s.SharedWithUserId == id && s.VirtualMachine.Status != VmStatus.Deleted)
            .OrderByDescending(s => s.SharedAt)
            .ToListAsync();

        var memberships = await _db.ProjectMembers
            .Include(m => m.Project).ThenInclude(p => p.VirtualMachines)
            .Include(m => m.Project).ThenInclude(p => p.Members)
            .Where(m => m.UserId == id)
            .OrderBy(m => m.Project.Name)
            .ToListAsync();

        var recentActivity = await _db.SystemLogs
            .AsNoTracking()
            .Where(l => l.UserId == id)
            .OrderByDescending(l => l.CreatedAtUtc)
            .Take(30)
            .ToListAsync();

        ViewData["Breadcrumbs"] = isAdmin
            ? new List<BreadcrumbItem> { new("Users", "/Users"), new(user.FullName) }
            : new List<BreadcrumbItem> { new("My Profile"), new(user.FullName) };

        return View(new UserDetailsViewModel
        {
            User = user,
            Role = roleLabel,
            CanEdit = isAdmin,
            OwnedVms = ownedVms,
            SharedVms = sharedVms,
            ProjectMemberships = memberships,
            RecentActivity = recentActivity
        });
    }
}
