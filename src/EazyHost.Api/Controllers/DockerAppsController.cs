using System.Security.Claims;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/docker-apps")]
public class DockerAppsController : ControllerBase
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

    [HttpGet("hosts")]
    public async Task<IActionResult> GetAccessibleHosts(CancellationToken ct)
    {
        var hosts = await _dockerApps.GetAccessibleDockerHostsAsync(UserId, IsSystemAdmin, ct);
        return Ok(hosts.Select(h => new
        {
            h.Id, h.Name, h.Host, h.Port, h.DockerStacksPath,
            h.DockerPortRangeStart, h.DockerPortRangeEnd,
            h.DockerReverseProxy, h.DockerBaseDomain,
            ClusterName = h.ProxmoxCluster?.Name
        }));
    }

    [HttpGet]
    public async Task<IActionResult> ListApps([FromQuery] Guid? projectId = null)
    {
        var query = _db.DockerAppInstances
            .Include(i => i.Project)
            .Include(i => i.DockerHostNode)
            .Include(i => i.Template)
            .Where(i => i.Status != DockerAppStatus.Deleted);

        if (projectId.HasValue)
            query = query.Where(i => i.ProjectId == projectId.Value);

        if (!IsSystemAdmin)
        {
            var myProjectIds = await _db.ProjectMembers
                .Where(m => m.UserId == UserId)
                .Select(m => m.ProjectId)
                .ToListAsync();
            query = query.Where(i => myProjectIds.Contains(i.ProjectId));
        }

        var apps = await query.OrderByDescending(i => i.CreatedAt)
            .Select(i => new
            {
                i.Id, i.Name, i.StackSlug, i.Status, i.ProjectId,
                ProjectName = i.Project.Name,
                i.DockerHostNodeId,
                HostName = i.DockerHostNode.Name,
                TemplateName = i.Template != null ? i.Template.Name : "Custom Compose",
                i.AssignedPortsJson, i.ProxyEnabled, i.DomainName,
                i.LastError, i.DeployedAtUtc, i.CreatedAt
            })
            .ToListAsync();

        return Ok(apps);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetApp(Guid id, CancellationToken ct)
    {
        var app = await _db.DockerAppInstances
            .Include(i => i.Project)
            .Include(i => i.DockerHostNode)
            .Include(i => i.Template).ThenInclude(t => t!.Variables)
            .Include(i => i.Jobs.OrderByDescending(j => j.CreatedAt).Take(10))
            .FirstOrDefaultAsync(i => i.Id == id && i.Status != DockerAppStatus.Deleted, ct);
        if (app == null) return NotFound();

        if (!await HasProjectRoleAsync(app.ProjectId, ProjectRole.Viewer)) return Forbid();

        var live = await _dockerApps.SyncInstanceStatusAsync(id, ct);
        var envVars = MaskSecrets(app, _dockerApps.DecryptEnvVars(app));

        return Ok(new
        {
            app.Id, app.Name, app.StackSlug, app.Status, app.ProjectId,
            ProjectName = app.Project.Name,
            HostName = app.DockerHostNode.Name,
            app.ComposeYamlSnapshot, EnvVars = envVars, app.ExtraEnvRaw,
            app.AssignedPortsJson, app.ProxyEnabled, app.DomainName, app.LastError,
            LiveStack = live,
            Jobs = app.Jobs.Select(j => new { j.Id, j.Action, j.Status, j.OutputLog, j.ErrorMessage, j.CreatedAt, j.CompletedAt })
        });
    }

    [HttpPost("deploy")]
    public async Task<IActionResult> Deploy([FromBody] DeployDockerAppRequest req, CancellationToken ct)
    {
        if (!await HasProjectRoleAsync(req.ProjectId, ProjectRole.Operator)) return Forbid();

        var allowedHosts = await _dockerApps.GetAccessibleDockerHostsAsync(UserId, IsSystemAdmin, ct);
        if (allowedHosts.All(h => h.Id != req.DockerHostNodeId))
            return Forbid();

        var instance = await _dockerApps.DeployAppAsync(req, UserId, ct);
        return Ok(new { instance.Id, instance.StackSlug, instance.Status, instance.LastError });
    }

    [HttpPost("{id:guid}/action")]
    public async Task<IActionResult> ExecuteAction(Guid id, [FromBody] AppActionRequest req, CancellationToken ct)
    {
        var app = await _db.DockerAppInstances.FindAsync([id], ct);
        if (app == null || app.Status == DockerAppStatus.Deleted) return NotFound();
        if (!await HasProjectRoleAsync(app.ProjectId, ProjectRole.Operator)) return Forbid();

        var result = await _dockerApps.ExecuteActionAsync(id, req.Action, UserId, ct);
        return result.Success ? Ok(result) : UnprocessableEntity(result);
    }

    [HttpPut("{id:guid}/config")]
    public async Task<IActionResult> UpdateConfig(Guid id, [FromBody] UpdateDockerAppConfigRequest req, CancellationToken ct)
    {
        var app = await _db.DockerAppInstances.FindAsync([id], ct);
        if (app == null || app.Status == DockerAppStatus.Deleted) return NotFound();
        if (!await HasProjectRoleAsync(app.ProjectId, ProjectRole.Operator)) return Forbid();

        var result = await _dockerApps.UpdateConfigAndApplyAsync(id, req, UserId, ct);
        return result.Success ? Ok(result) : UnprocessableEntity(result);
    }

    [HttpGet("{id:guid}/logs")]
    public async Task<IActionResult> GetLogs(Guid id, [FromQuery] string? service = null, [FromQuery] int tail = 200, CancellationToken ct = default)
    {
        var app = await _db.DockerAppInstances.FindAsync([id], ct);
        if (app == null || app.Status == DockerAppStatus.Deleted) return NotFound();
        if (!await HasProjectRoleAsync(app.ProjectId, ProjectRole.Viewer)) return Forbid();

        return Ok(await _dockerApps.GetLogsAsync(id, service, tail, ct));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Uninstall(Guid id, [FromQuery] bool removeVolumes = false, CancellationToken ct = default)
    {
        var app = await _db.DockerAppInstances.FindAsync([id], ct);
        if (app == null || app.Status == DockerAppStatus.Deleted) return NotFound();
        if (!await HasProjectRoleAsync(app.ProjectId, ProjectRole.Admin)) return Forbid();

        var result = await _dockerApps.UninstallAppAsync(id, removeVolumes, UserId, ct);
        return result.Success ? Ok(result) : UnprocessableEntity(result);
    }

    private async Task<bool> HasProjectRoleAsync(Guid projectId, ProjectRole minimumRole)
    {
        if (IsSystemAdmin) return true;
        var member = await _db.ProjectMembers.FirstOrDefaultAsync(m => m.ProjectId == projectId && m.UserId == UserId);
        return member != null && member.Role >= minimumRole;
    }

    private static Dictionary<string, string> MaskSecrets(DockerAppInstance app, Dictionary<string, string> raw)
    {
        var secretKeys = app.Template?.Variables
            .Where(v => v.Type == DockerAppVariableType.Secret)
            .Select(v => v.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new();

        return raw.ToDictionary(
            kv => kv.Key,
            kv => secretKeys.Contains(kv.Key) && !string.IsNullOrEmpty(kv.Value) ? "••••••••" : kv.Value);
    }

    public record AppActionRequest(DockerAppJobAction Action);
}

