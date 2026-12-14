using System.Security.Claims;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize]
public class DockerAppsController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly IDockerAppService _dockerApps;

    public DockerAppsController(EazyHostDbContext db, IDockerAppService dockerApps)
    {
        _db = db;
        _dockerApps = dockerApps;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private bool IsSystemAdmin => User.IsInRole(DbSeeder.AdminRole);

    [HttpGet("/Apps")]
    public async Task<IActionResult> Index(Guid? projectId = null)
    {
        ViewData["Breadcrumbs"] = new List<BreadcrumbItem> { new("Docker Apps") };

        var projects = await GetUserProjectsAsync();
        var allowedProjectIds = projects.Select(p => p.Id).ToHashSet();

        var query = _db.DockerAppInstances
            .Include(i => i.Project)
            .Include(i => i.DockerHostNode)
            .Include(i => i.Template)
            .Include(i => i.DeployedByUser)
            .Where(i => i.Status != DockerAppStatus.Deleted);

        if (!IsSystemAdmin)
            query = query.Where(i => allowedProjectIds.Contains(i.ProjectId));
        if (projectId.HasValue)
            query = query.Where(i => i.ProjectId == projectId.Value);

        var apps = await query.OrderByDescending(i => i.CreatedAt).ToListAsync();
        ViewBag.Projects = projects;
        ViewBag.SelectedProjectId = projectId;
        return View(apps);
    }

    [HttpGet("/Apps/Catalog")]
    public async Task<IActionResult> Catalog(Guid? projectId = null, CancellationToken ct = default)
    {
        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("Docker Apps", "/Apps"),
            new("App Catalog")
        };

        var templates = await _db.DockerAppTemplates
            .Include(t => t.Variables.OrderBy(v => v.SortOrder))
            .Where(t => t.IsActive)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .ToListAsync(ct);

        var deployableProjects = await GetDeployableProjectsAsync();
        var dockerHosts = await _dockerApps.GetAccessibleDockerHostsAsync(UserId, IsSystemAdmin, ct);
        var registries = await _db.DockerRegistries.Where(r => r.IsActive).OrderBy(r => r.Name).ToListAsync(ct);

        ViewBag.Projects = deployableProjects;
        ViewBag.SelectedProjectId = projectId ?? deployableProjects.FirstOrDefault()?.Id;
        ViewBag.DockerHosts = dockerHosts;
        ViewBag.Registries = registries;
        return View(templates);
    }

    [HttpGet("/Apps/Catalog/Defaults")]
    public async Task<IActionResult> GetDeployDefaults(Guid templateId, Guid? nodeId = null, CancellationToken ct = default)
    {
        var template = await _db.DockerAppTemplates
            .Include(t => t.Variables.OrderBy(v => v.SortOrder))
            .FirstOrDefaultAsync(t => t.Id == templateId && t.IsActive, ct);
        if (template == null) return NotFound();

        ProxmoxNode? node = null;
        if (nodeId.HasValue)
        {
            var hosts = await _dockerApps.GetAccessibleDockerHostsAsync(UserId, IsSystemAdmin, ct);
            node = hosts.FirstOrDefault(h => h.Id == nodeId.Value);
        }

        var defaults = await _dockerApps.BuildDeployDefaultsAsync(template, node, ct);
        return Json(new
        {
            defaults,
            baseDomain = node?.DockerBaseDomain,
            reverseProxy = node?.DockerReverseProxy.ToString() ?? "None",
            supportsProxy = template.SupportsReverseProxy && node != null && node.DockerReverseProxy != DockerReverseProxyType.None
        });
    }

    [HttpPost("/Apps/Deploy")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deploy(
        Guid projectId,
        Guid dockerHostNodeId,
        Guid? templateId,
        Guid? registryId,
        string name,
        string? stackSlug,
        string? customComposeYaml,
        string? extraEnvRaw,
        bool proxyEnabled,
        string? domainName,
        CancellationToken ct = default)
    {
        if (!await HasProjectRoleAsync(projectId, ProjectRole.Operator))
            return Forbid();

        var hosts = await _dockerApps.GetAccessibleDockerHostsAsync(UserId, IsSystemAdmin, ct);
        if (hosts.All(h => h.Id != dockerHostNodeId))
        {
            TempData["Error"] = "You do not have access to the selected Docker Host.";
            return RedirectToAction(nameof(Catalog), new { projectId });
        }

        var envVars = ExtractFormEnvVars();
        try
        {
            var instance = await _dockerApps.DeployAppAsync(new DeployDockerAppRequest
            {
                ProjectId = projectId,
                DockerHostNodeId = dockerHostNodeId,
                TemplateId = templateId,
                RegistryId = registryId,
                Name = string.IsNullOrWhiteSpace(name) ? "docker-app" : name.Trim(),
                StackSlug = stackSlug,
                CustomComposeYaml = customComposeYaml,
                EnvVars = envVars,
                ExtraEnvRaw = extraEnvRaw,
                ProxyEnabled = proxyEnabled,
                DomainName = domainName
            }, UserId, ct);

            if (instance.Status == DockerAppStatus.Error)
                TempData["Error"] = $"Deployment failed: {instance.LastError}";
            else
                TempData["Success"] = $"Deployed '{instance.Name}' ({instance.StackSlug}) successfully.";

            return RedirectToAction(nameof(Details), new { id = instance.Id });
        }
        catch (Exception ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction(nameof(Catalog), new { projectId });
        }
    }

    [HttpGet("/Apps/{id:guid}")]
    public async Task<IActionResult> Details(Guid id, CancellationToken ct = default)
    {
        var app = await _db.DockerAppInstances
            .Include(i => i.Project)
            .Include(i => i.DockerHostNode)
            .Include(i => i.Template).ThenInclude(t => t!.Variables.OrderBy(v => v.SortOrder))
            .Include(i => i.Registry)
            .Include(i => i.DeployedByUser)
            .Include(i => i.Jobs.OrderByDescending(j => j.CreatedAt).Take(15))
            .FirstOrDefaultAsync(i => i.Id == id && i.Status != DockerAppStatus.Deleted, ct);
        if (app == null) return NotFound();

        var myRole = await GetProjectRoleAsync(app.ProjectId);
        if (!IsSystemAdmin && myRole == null) return Forbid();

        var liveStack = await _dockerApps.SyncInstanceStatusAsync(id, ct);
        var decryptedEnv = _dockerApps.DecryptEnvVars(app);
        var registries = await _db.DockerRegistries.Where(r => r.IsActive).OrderBy(r => r.Name).ToListAsync(ct);

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("Docker Apps", "/Apps"),
            new(app.Name)
        };

        ViewBag.LiveStack = liveStack;
        ViewBag.EnvVars = decryptedEnv;
        ViewBag.Registries = registries;
        ViewBag.CanOperate = IsSystemAdmin || myRole >= ProjectRole.Operator;
        ViewBag.CanDelete = IsSystemAdmin || myRole >= ProjectRole.Admin;
        return View(app);
    }

    [HttpPost("/Apps/{id:guid}/Action")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Action(Guid id, DockerAppJobAction action, CancellationToken ct = default)
    {
        var app = await _db.DockerAppInstances.FindAsync([id], ct);
        if (app == null || app.Status == DockerAppStatus.Deleted) return NotFound();
        if (!await HasProjectRoleAsync(app.ProjectId, ProjectRole.Operator)) return Forbid();

        var res = await _dockerApps.ExecuteActionAsync(id, action, UserId, ct);
        if (res.Success)
            TempData["Success"] = $"Executed '{action}' on '{app.Name}'.";
        else
            TempData["Error"] = res.ErrorMessage ?? $"Failed to execute '{action}'.";

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("/Apps/{id:guid}/UpdateConfig")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateConfig(
        Guid id,
        string? composeYaml,
        string? extraEnvRaw,
        bool proxyEnabled,
        string? domainName,
        Guid? registryId,
        CancellationToken ct = default)
    {
        var app = await _db.DockerAppInstances.FindAsync([id], ct);
        if (app == null || app.Status == DockerAppStatus.Deleted) return NotFound();
        if (!await HasProjectRoleAsync(app.ProjectId, ProjectRole.Operator)) return Forbid();

        var res = await _dockerApps.UpdateConfigAndApplyAsync(id, new UpdateDockerAppConfigRequest
        {
            EnvVars = ExtractFormEnvVars(),
            ExtraEnvRaw = extraEnvRaw,
            ComposeYaml = composeYaml,
            ProxyEnabled = proxyEnabled,
            DomainName = domainName,
            RegistryId = registryId
        }, UserId, ct);

        if (res.Success)
            TempData["Success"] = $"Updated configuration and redeployed '{app.Name}'.";
        else
            TempData["Error"] = res.ErrorMessage ?? "Configuration update failed.";

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet("/Apps/{id:guid}/Logs")]
    public async Task<IActionResult> Logs(Guid id, string? service = null, int tail = 200, CancellationToken ct = default)
    {
        var app = await _db.DockerAppInstances.FindAsync([id], ct);
        if (app == null || app.Status == DockerAppStatus.Deleted) return NotFound();
        if (!await HasProjectRoleAsync(app.ProjectId, ProjectRole.Viewer)) return Forbid();

        try
        {
            var logs = await _dockerApps.GetLogsAsync(id, service, tail, ct);
            return Json(logs);
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("/Apps/{id:guid}/Uninstall")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Uninstall(Guid id, bool removeVolumes = false, CancellationToken ct = default)
    {
        var app = await _db.DockerAppInstances.FindAsync([id], ct);
        if (app == null || app.Status == DockerAppStatus.Deleted) return NotFound();
        if (!await HasProjectRoleAsync(app.ProjectId, ProjectRole.Admin)) return Forbid();

        var projectId = app.ProjectId;
        var res = await _dockerApps.UninstallAppAsync(id, removeVolumes, UserId, ct);
        if (res.Success)
        {
            TempData["Success"] = $"Uninstalled '{app.Name}'.";
            return RedirectToAction(nameof(Index), new { projectId });
        }

        TempData["Error"] = res.ErrorMessage ?? "Uninstall failed.";
        return RedirectToAction(nameof(Details), new { id });
    }

    private Dictionary<string, string> ExtractFormEnvVars()
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in Request.Form.Keys)
        {
            if (key.StartsWith("env[", StringComparison.Ordinal) && key.EndsWith(']'))
            {
                var envKey = key[4..^1];
                if (!string.IsNullOrWhiteSpace(envKey))
                    dict[envKey] = Request.Form[key].ToString();
            }
        }
        return dict;
    }

    private async Task<List<Project>> GetUserProjectsAsync()
    {
        var q = _db.Projects.Where(p => p.IsActive);
        if (!IsSystemAdmin)
            q = q.Where(p => p.Members.Any(m => m.UserId == UserId));
        return await q.OrderBy(p => p.Name).ToListAsync();
    }

    private async Task<List<Project>> GetDeployableProjectsAsync()
    {
        var q = _db.Projects.Where(p => p.IsActive);
        if (!IsSystemAdmin)
            q = q.Where(p => p.Members.Any(m => m.UserId == UserId && m.Role >= ProjectRole.Operator));
        return await q.OrderBy(p => p.Name).ToListAsync();
    }

    private async Task<ProjectRole?> GetProjectRoleAsync(Guid projectId) =>
        (await _db.ProjectMembers.FirstOrDefaultAsync(m => m.ProjectId == projectId && m.UserId == UserId))?.Role;

    private async Task<bool> HasProjectRoleAsync(Guid projectId, ProjectRole minRole)
    {
        if (IsSystemAdmin) return true;
        var role = await GetProjectRoleAsync(projectId);
        return role.HasValue && role.Value >= minRole;
    }
}

