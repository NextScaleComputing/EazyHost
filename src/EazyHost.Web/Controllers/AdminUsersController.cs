using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
public class AdminUsersController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public AdminUsersController(EazyHostDbContext db, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _userManager = userManager;
    }

    [HttpGet("/Users")]
    [HttpGet("/Admin/Users")]
    public async Task<IActionResult> Users()
    {
        var users = await _db.Users
            .Include(u => u.VirtualMachines)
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
                VmCount = u.VirtualMachines.Count(v => v.Status != VmStatus.Deleted),
                CreatedAt = u.CreatedAt
            });
        }

        return View("~/Views/Admin/Users.cshtml", rows);
    }

    [HttpPost("/Users/Create")]
    [HttpPost("/Admin/CreateUser")]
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

        TempData["Success"] = $"Created enterprise user '{user.FullName}' ({user.Email}) as {assignedRole}.";
        return RedirectToAction(nameof(Users));
    }

    [HttpPost("/Users/Edit")]
    [HttpPost("/Admin/EditUser")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditUser(string id, string fullName, string email, string role, string? newPassword, string? returnUrl = null)
    {
        var redirect = () => !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? (IActionResult)LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Users));

        var user = await _userManager.FindByIdAsync(id);
        if (user == null) return redirect();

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
            return redirect();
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
                return redirect();
            }
        }

        TempData["Success"] = $"Updated user '{user.FullName}'.";
        return redirect();
    }
}
