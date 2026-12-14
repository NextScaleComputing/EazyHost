using System.ComponentModel.DataAnnotations;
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
    private readonly SignInManager<ApplicationUser> _signInManager;

    public UsersController(
        EazyHostDbContext db,
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager)
    {
        _db = db;
        _userManager = userManager;
        _signInManager = signInManager;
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
            IsSelf = string.Equals(currentUserId, id, StringComparison.Ordinal),
            OwnedVms = ownedVms,
            SharedVms = sharedVms,
            ProjectMemberships = memberships,
            RecentActivity = recentActivity
        });
    }

    [HttpPost("/Users/Profile")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateProfile(
        string fullName,
        string email,
        string? currentPassword = null,
        string? newPassword = null,
        string? confirmPassword = null)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var trimmedName = (fullName ?? string.Empty).Trim();
        var trimmedEmail = (email ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(trimmedName) || trimmedName.Length > 150)
        {
            TempData["Error"] = "Full name is required (max 150 characters).";
            return Redirect($"/Users/{user.Id}");
        }

        if (string.IsNullOrWhiteSpace(trimmedEmail) || !new EmailAddressAttribute().IsValid(trimmedEmail))
        {
            TempData["Error"] = "Please enter a valid email address.";
            return Redirect($"/Users/{user.Id}");
        }

        var emailChanged = !string.Equals(trimmedEmail, user.Email, StringComparison.OrdinalIgnoreCase);
        var passwordChanged = !string.IsNullOrWhiteSpace(newPassword);

        if (passwordChanged && !string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            TempData["Error"] = "New password and confirmation do not match.";
            return Redirect($"/Users/{user.Id}");
        }

        if (emailChanged || passwordChanged)
        {
            if (string.IsNullOrWhiteSpace(currentPassword) || !await _userManager.CheckPasswordAsync(user, currentPassword))
            {
                TempData["Error"] = "Current password is incorrect.";
                return Redirect($"/Users/{user.Id}");
            }
        }

        if (emailChanged)
        {
            var existing = await _userManager.FindByEmailAsync(trimmedEmail)
                ?? await _userManager.FindByNameAsync(trimmedEmail);
            if (existing != null && !string.Equals(existing.Id, user.Id, StringComparison.Ordinal))
            {
                TempData["Error"] = $"Email '{trimmedEmail}' is already in use by another account.";
                return Redirect($"/Users/{user.Id}");
            }
        }

        if (!string.Equals(user.FullName, trimmedName, StringComparison.Ordinal))
        {
            user.FullName = trimmedName;
            var nameRes = await _userManager.UpdateAsync(user);
            if (!nameRes.Succeeded)
            {
                TempData["Error"] = string.Join(" ", nameRes.Errors.Select(e => e.Description));
                return Redirect($"/Users/{user.Id}");
            }
        }

        if (emailChanged)
        {
            var emailRes = await _userManager.SetEmailAsync(user, trimmedEmail);
            if (!emailRes.Succeeded)
            {
                TempData["Error"] = string.Join(" ", emailRes.Errors.Select(e => e.Description));
                return Redirect($"/Users/{user.Id}");
            }

            var userNameRes = await _userManager.SetUserNameAsync(user, trimmedEmail);
            if (!userNameRes.Succeeded)
            {
                TempData["Error"] = string.Join(" ", userNameRes.Errors.Select(e => e.Description));
                return Redirect($"/Users/{user.Id}");
            }
        }

        if (passwordChanged)
        {
            var pwdRes = await _userManager.ChangePasswordAsync(user, currentPassword!, newPassword!);
            if (!pwdRes.Succeeded)
            {
                TempData["Error"] = string.Join(" ", pwdRes.Errors.Select(e => e.Description));
                return Redirect($"/Users/{user.Id}");
            }
        }

        await _signInManager.RefreshSignInAsync(user);

        TempData["Success"] = passwordChanged
            ? "Your profile and password have been updated."
            : (emailChanged ? "Your profile and login email have been updated." : "Your profile has been updated.");

        return Redirect($"/Users/{user.Id}");
    }
}
