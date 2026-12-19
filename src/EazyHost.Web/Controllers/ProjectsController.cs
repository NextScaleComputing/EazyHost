using System.Security.Claims;
using System.Text.RegularExpressions;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize]
public class ProjectsController : Controller
{
    private readonly EazyHostDbContext _db;

    public ProjectsController(EazyHostDbContext db)
    {
        _db = db;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private bool IsSystemAdmin => User.IsInRole(DbSeeder.AdminRole);

    [HttpGet("/Projects")]
    public async Task<IActionResult> Index()
    {
        ViewData["Breadcrumbs"] = new List<BreadcrumbItem> { new("Projects") };

        var query = _db.Projects
            .Include(p => p.Members)
            .Include(p => p.VirtualMachines)
            .AsQueryable();

        if (!IsSystemAdmin)
            query = query.Where(p => p.Members.Any(m => m.UserId == UserId));

        var projects = await query.OrderBy(p => p.Name).ToListAsync();
        var items = projects.Select(p => new ProjectListItemViewModel
        {
            Project = p,
            MyRole = p.Members.FirstOrDefault(m => m.UserId == UserId)?.Role,
            VmCount = p.VirtualMachines.Count(v => v.Status != VmStatus.Deleted),
            RunningVmCount = p.VirtualMachines.Count(v => v.Status == VmStatus.Running),
            MemberCount = p.Members.Count
        }).ToList();

        return View(items);
    }

    [HttpGet("/Projects/{id:guid}")]
    public async Task<IActionResult> Details(Guid id)
    {
        var project = await _db.Projects
            .Include(p => p.CreatedByUser)
            .Include(p => p.Members).ThenInclude(m => m.User)
            .Include(p => p.VmSuffixes)
            .FirstOrDefaultAsync(p => p.Id == id);
        if (project == null) return NotFound();

        var myRole = project.Members.FirstOrDefault(m => m.UserId == UserId)?.Role;
        if (!IsSystemAdmin && myRole == null) return Forbid();

        var vms = await _db.VirtualMachines
            .Include(v => v.User)
            .Include(v => v.VmPlan)
            .Include(v => v.OsTemplate)
            .Include(v => v.AssignedIp)
            .Include(v => v.ProxmoxNode).ThenInclude(n => n.ProxmoxCluster)
            .Where(v => v.ProjectId == id && v.Status != VmStatus.Deleted)
            .OrderByDescending(v => v.CreatedAt)
            .ToListAsync();

        var canManageVms = IsSystemAdmin || myRole is ProjectRole.Owner or ProjectRole.Admin;
        var assignableVms = canManageVms
            ? await _db.VirtualMachines
                .Include(v => v.Project)
                .Include(v => v.ProxmoxNode)
                .Where(v => v.Status != VmStatus.Deleted && v.ProjectId != id && (IsSystemAdmin || v.UserId == UserId))
                .OrderBy(v => v.Hostname)
                .ToListAsync()
            : new List<VirtualMachine>();

        var dockerApps = await _db.DockerAppInstances
            .Include(a => a.DockerHostNode)
            .Include(a => a.Template)
            .Where(a => a.ProjectId == id && a.Status != DockerAppStatus.Deleted)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync();

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("Projects", "/Projects"),
            new(project.Name)
        };

        return View(new ProjectDetailsViewModel
        {
            Project = project,
            MyRole = myRole,
            IsSystemAdmin = IsSystemAdmin,
            Vms = vms,
            DockerApps = dockerApps,
            Members = project.Members.OrderByDescending(m => m.Role).ThenBy(m => m.User.FullName).ToList(),
            VmSuffixes = project.VmSuffixes.OrderByDescending(s => s.IsDefault).ThenBy(s => s.Suffix).ToList(),
            AssignableVms = assignableVms
        });
    }

    [HttpPost("/Projects/Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string name, string? code, string? description)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            TempData["Error"] = "Project name is required.";
            return RedirectToAction(nameof(Index));
        }

        var slug = await GenerateUniqueSlugAsync(name);
        var project = new Project
        {
            Name = name.Trim(),
            Slug = slug,
            Code = string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant(),
            Description = description?.Trim(),
            CreatedByUserId = UserId,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        project.Members.Add(new ProjectMember
        {
            UserId = UserId,
            Role = ProjectRole.Owner,
            JoinedAt = DateTime.UtcNow
        });

        _db.Projects.Add(project);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Created project '{project.Name}'.";
        return RedirectToAction(nameof(Details), new { id = project.Id });
    }

    [HttpPost("/Projects/Edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(Guid id, string name, string? code, string? description)
    {
        var (project, myRole) = await LoadProjectWithRoleAsync(id);
        if (project == null) return NotFound();
        if (!IsSystemAdmin && myRole is not (ProjectRole.Owner or ProjectRole.Admin)) return Forbid();

        if (!string.IsNullOrWhiteSpace(name)) project.Name = name.Trim();
        project.Code = string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();
        project.Description = description?.Trim();
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Updated project '{project.Name}'.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("/Projects/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id)
    {
        var (project, myRole) = await LoadProjectWithRoleAsync(id);
        if (project == null) return NotFound();
        if (!IsSystemAdmin && myRole != ProjectRole.Owner) return Forbid();

        _db.Projects.Remove(project);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Deleted project '{project.Name}'. Tagged VMs were kept as unassigned.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/Projects/AddMember")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddMember(Guid projectId, string email, ProjectRole role)
    {
        var (project, myRole) = await LoadProjectWithRoleAsync(projectId);
        if (project == null) return NotFound();
        if (!IsSystemAdmin && myRole is not (ProjectRole.Owner or ProjectRole.Admin)) return Forbid();

        if (role == ProjectRole.Owner && !IsSystemAdmin && myRole != ProjectRole.Owner)
        {
            TempData["Error"] = "Only a Project Owner or System Admin can assign the Owner role.";
            return RedirectToAction(nameof(Details), new { id = projectId });
        }

        var normalized = (email ?? string.Empty).Trim().ToUpperInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.NormalizedEmail == normalized);
        if (user == null)
        {
            TempData["Error"] = $"No user account found with email '{email}'.";
            return RedirectToAction(nameof(Details), new { id = projectId });
        }

        var existing = project.Members.FirstOrDefault(m => m.UserId == user.Id);
        if (existing != null)
        {
            existing.Role = role;
            TempData["Success"] = $"Updated {user.FullName}'s role to {role}.";
        }
        else
        {
            _db.ProjectMembers.Add(new ProjectMember
            {
                ProjectId = projectId,
                UserId = user.Id,
                Role = role,
                JoinedAt = DateTime.UtcNow
            });
            TempData["Success"] = $"Added {user.FullName} to '{project.Name}' as {role}.";
        }

        await _db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = projectId });
    }

    [HttpPost("/Projects/UpdateMemberRole")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateMemberRole(Guid projectId, Guid memberId, ProjectRole role)
    {
        var (project, myRole) = await LoadProjectWithRoleAsync(projectId);
        if (project == null) return NotFound();
        if (!IsSystemAdmin && myRole is not (ProjectRole.Owner or ProjectRole.Admin)) return Forbid();

        var member = project.Members.FirstOrDefault(m => m.Id == memberId);
        if (member == null) return RedirectToAction(nameof(Details), new { id = projectId });

        if ((member.Role == ProjectRole.Owner || role == ProjectRole.Owner) && !IsSystemAdmin && myRole != ProjectRole.Owner)
        {
            TempData["Error"] = "Only a Project Owner or System Admin can change Owner roles.";
            return RedirectToAction(nameof(Details), new { id = projectId });
        }

        if (member.Role == ProjectRole.Owner && role != ProjectRole.Owner && project.Members.Count(m => m.Role == ProjectRole.Owner) <= 1)
        {
            TempData["Error"] = "A project must keep at least one Owner.";
            return RedirectToAction(nameof(Details), new { id = projectId });
        }

        member.Role = role;
        await _db.SaveChangesAsync();
        TempData["Success"] = "Updated member role.";
        return RedirectToAction(nameof(Details), new { id = projectId });
    }

    [HttpPost("/Projects/RemoveMember")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveMember(Guid projectId, Guid memberId)
    {
        var (project, myRole) = await LoadProjectWithRoleAsync(projectId);
        if (project == null) return NotFound();
        if (!IsSystemAdmin && myRole is not (ProjectRole.Owner or ProjectRole.Admin)) return Forbid();

        var member = project.Members.FirstOrDefault(m => m.Id == memberId);
        if (member == null) return RedirectToAction(nameof(Details), new { id = projectId });

        if (member.Role == ProjectRole.Owner && !IsSystemAdmin && myRole != ProjectRole.Owner)
        {
            TempData["Error"] = "Only a Project Owner or System Admin can remove an Owner.";
            return RedirectToAction(nameof(Details), new { id = projectId });
        }

        if (member.Role == ProjectRole.Owner && project.Members.Count(m => m.Role == ProjectRole.Owner) <= 1)
        {
            TempData["Error"] = "Cannot remove the last Owner from a project.";
            return RedirectToAction(nameof(Details), new { id = projectId });
        }

        _db.ProjectMembers.Remove(member);
        await _db.SaveChangesAsync();
        TempData["Success"] = "Removed member from project.";
        return RedirectToAction(nameof(Details), new { id = projectId });
    }

    [HttpPost("/Projects/AssignVm")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignVm(Guid projectId, Guid virtualMachineId)
    {
        var (project, myRole) = await LoadProjectWithRoleAsync(projectId);
        if (project == null) return NotFound();
        if (!IsSystemAdmin && myRole is not (ProjectRole.Owner or ProjectRole.Admin)) return Forbid();

        var vm = await _db.VirtualMachines.FirstOrDefaultAsync(v => v.Id == virtualMachineId && v.Status != VmStatus.Deleted);
        if (vm == null || (!IsSystemAdmin && vm.UserId != UserId))
        {
            TempData["Error"] = "You can only assign VMs you own (or as System Admin).";
            return RedirectToAction(nameof(Details), new { id = projectId });
        }

        vm.ProjectId = projectId;
        vm.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Tagged '{vm.Hostname}' into project '{project.Name}'.";
        return RedirectToAction(nameof(Details), new { id = projectId });
    }

    [HttpPost("/Projects/UnassignVm")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UnassignVm(Guid projectId, Guid virtualMachineId)
    {
        var (project, myRole) = await LoadProjectWithRoleAsync(projectId);
        if (project == null) return NotFound();
        if (!IsSystemAdmin && myRole is not (ProjectRole.Owner or ProjectRole.Admin)) return Forbid();

        var vm = await _db.VirtualMachines.FirstOrDefaultAsync(v => v.Id == virtualMachineId && v.ProjectId == projectId);
        if (vm != null)
        {
            vm.ProjectId = null;
            vm.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Removed '{vm.Hostname}' from project '{project.Name}'.";
        }

        return RedirectToAction(nameof(Details), new { id = projectId });
    }

    [HttpPost("/Projects/{id:guid}/Suffixes/Add")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddSuffix(Guid id, string suffix, bool isDefault = false)
    {
        var (project, role) = await LoadProjectWithRoleAsync(id);
        if (project == null) return NotFound();
        if (!IsSystemAdmin && role is not (ProjectRole.Owner or ProjectRole.Admin)) return Forbid();

        var clean = NormalizeSuffix(suffix);
        if (string.IsNullOrWhiteSpace(clean) || !Regex.IsMatch(clean, @"^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$"))
        {
            TempData["Error"] = "Please enter a valid domain suffix (e.g. customer.eazytrax.com).";
            return RedirectToAction(nameof(Details), new { id });
        }

        var existing = await _db.ProjectVmSuffixes.Where(s => s.ProjectId == id).ToListAsync();
        if (existing.Any(s => s.Suffix.Equals(clean, StringComparison.OrdinalIgnoreCase)))
        {
            TempData["Error"] = $"Suffix '{clean}' already exists in this project.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (isDefault || existing.Count == 0)
        {
            foreach (var s in existing) s.IsDefault = false;
            isDefault = true;
        }

        _db.ProjectVmSuffixes.Add(new ProjectVmSuffix
        {
            ProjectId = id,
            Suffix = clean,
            IsDefault = isDefault,
            CreatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Added VM suffix '{clean}'.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("/Projects/{id:guid}/Suffixes/SetDefault")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetDefaultSuffix(Guid id, Guid suffixId)
    {
        var (project, role) = await LoadProjectWithRoleAsync(id);
        if (project == null) return NotFound();
        if (!IsSystemAdmin && role is not (ProjectRole.Owner or ProjectRole.Admin)) return Forbid();

        var all = await _db.ProjectVmSuffixes.Where(s => s.ProjectId == id).ToListAsync();
        if (all.All(s => s.Id != suffixId)) return NotFound();

        foreach (var s in all) s.IsDefault = s.Id == suffixId;
        await _db.SaveChangesAsync();
        TempData["Success"] = "Updated default VM suffix.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("/Projects/{id:guid}/Suffixes/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSuffix(Guid id, Guid suffixId)
    {
        var (project, role) = await LoadProjectWithRoleAsync(id);
        if (project == null) return NotFound();
        if (!IsSystemAdmin && role is not (ProjectRole.Owner or ProjectRole.Admin)) return Forbid();

        var target = await _db.ProjectVmSuffixes.FirstOrDefaultAsync(s => s.Id == suffixId && s.ProjectId == id);
        if (target != null)
        {
            var wasDefault = target.IsDefault;
            _db.ProjectVmSuffixes.Remove(target);
            await _db.SaveChangesAsync();

            if (wasDefault)
            {
                var next = await _db.ProjectVmSuffixes.Where(s => s.ProjectId == id).OrderBy(s => s.CreatedAt).FirstOrDefaultAsync();
                if (next != null)
                {
                    next.IsDefault = true;
                    await _db.SaveChangesAsync();
                }
            }
            TempData["Success"] = $"Removed VM suffix '{target.Suffix}'.";
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    private static string NormalizeSuffix(string? raw) =>
        (raw ?? string.Empty).Trim().TrimStart('.').TrimEnd('.').ToLowerInvariant();

    private async Task<(Project? Project, ProjectRole? Role)> LoadProjectWithRoleAsync(Guid id)
    {
        var project = await _db.Projects.Include(p => p.Members).FirstOrDefaultAsync(p => p.Id == id);
        return (project, project?.Members.FirstOrDefault(m => m.UserId == UserId)?.Role);
    }

    private async Task<string> GenerateUniqueSlugAsync(string name)
    {
        var baseSlug = Regex.Replace(name.Trim().ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        if (string.IsNullOrWhiteSpace(baseSlug)) baseSlug = "project";
        var slug = baseSlug;
        var suffix = 2;
        while (await _db.Projects.AnyAsync(p => p.Slug == slug))
            slug = $"{baseSlug}-{suffix++}";
        return slug;
    }
}
