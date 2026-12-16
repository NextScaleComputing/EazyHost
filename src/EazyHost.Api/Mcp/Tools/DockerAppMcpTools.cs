using System.ComponentModel;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace EazyHost.Api.Mcp.Tools;

[McpServerToolType]
public sealed class DockerAppMcpTools
{
    private readonly EazyHostDbContext _db;
    private readonly IDockerAppService _dockerApps;
    private readonly IMcpUserContext _user;

    public DockerAppMcpTools(EazyHostDbContext db, IDockerAppService dockerApps, IMcpUserContext user)
    {
        _db = db;
        _dockerApps = dockerApps;
        _user = user;
    }

    [McpServerTool(Name = "list_docker_hosts", ReadOnly = true, Idempotent = true)]
    [Description("Lists Docker host nodes accessible to the caller for deploying Docker Compose applications.")]
    public async Task<string> ListDockerHostsAsync(CancellationToken ct = default)
    {
        _user.RequireAuthenticated();
        var hosts = await _dockerApps.GetAccessibleDockerHostsAsync(_user.UserId, _user.IsAdmin, ct);

        return McpJson.Serialize(new
        {
            count = hosts.Count,
            hosts = hosts.Select(h => new
            {
                h.Id,
                h.Name,
                h.Host,
                h.Port,
                h.DockerStacksPath,
                h.DockerPortRangeStart,
                h.DockerPortRangeEnd,
                ReverseProxy = h.DockerReverseProxy.ToString(),
                h.DockerBaseDomain,
                ClusterName = h.ProxmoxCluster?.Name
            })
        });
    }

    [McpServerTool(Name = "list_docker_catalog", ReadOnly = true, Idempotent = true)]
    [Description("Lists curated Docker Compose application templates in the catalog, including configurable environment variables.")]
    public async Task<string> ListDockerCatalogAsync(
        [Description("Optional category filter (e.g., Databases, Monitoring, Productivity).")] string? category = null,
        [Description("For admins, include inactive templates (default false).")] bool includeInactive = false,
        CancellationToken ct = default)
    {
        _user.RequireAuthenticated();

        var query = _db.DockerAppTemplates
            .AsNoTracking()
            .Include(t => t.Variables.OrderBy(v => v.SortOrder))
            .AsQueryable();

        if (!includeInactive || !_user.IsAdmin)
            query = query.Where(t => t.IsActive);

        if (!string.IsNullOrWhiteSpace(category))
            query = query.Where(t => t.Category == category);

        var templates = await query
            .OrderBy(t => t.SortOrder)
            .ThenBy(t => t.Name)
            .Select(t => new
            {
                t.Id,
                t.Name,
                t.Slug,
                t.Category,
                t.Description,
                t.Version,
                t.SupportsReverseProxy,
                t.DefaultServiceName,
                t.DefaultContainerPort,
                t.IsActive,
                Variables = t.Variables.OrderBy(v => v.SortOrder).Select(v => new
                {
                    v.Key,
                    v.Label,
                    v.Description,
                    Type = v.Type.ToString(),
                    DefaultValue = v.Type == DockerAppVariableType.Secret ? null : v.DefaultValue,
                    v.IsRequired,
                    v.AutoGenerate
                })
            })
            .ToListAsync(ct);

        return McpJson.Serialize(new { count = templates.Count, templates });
    }

    [McpServerTool(Name = "list_docker_apps", ReadOnly = true, Idempotent = true)]
    [Description("Lists deployed Docker app stacks accessible to the caller, optionally filtered by project.")]
    public async Task<string> ListDockerAppsAsync(
        [Description("Optional project GUID filter.")] Guid? projectId = null,
        CancellationToken ct = default)
    {
        _user.RequireAuthenticated();

        var query = _db.DockerAppInstances
            .AsNoTracking()
            .Include(i => i.Project)
            .Include(i => i.DockerHostNode)
            .Include(i => i.Template)
            .Where(i => i.Status != DockerAppStatus.Deleted);

        if (projectId.HasValue)
            query = query.Where(i => i.ProjectId == projectId.Value);

        if (!_user.IsAdmin)
        {
            var myProjectIds = await _db.ProjectMembers
                .AsNoTracking()
                .Where(m => m.UserId == _user.UserId)
                .Select(m => m.ProjectId)
                .ToListAsync(ct);

            query = query.Where(i => myProjectIds.Contains(i.ProjectId));
        }

        var apps = await query
            .OrderByDescending(i => i.CreatedAt)
            .Select(i => new
            {
                i.Id,
                i.Name,
                i.StackSlug,
                Status = i.Status.ToString(),
                i.ProjectId,
                ProjectName = i.Project.Name,
                i.DockerHostNodeId,
                HostName = i.DockerHostNode.Name,
                TemplateName = i.Template != null ? i.Template.Name : "Custom Compose",
                i.AssignedPortsJson,
                i.ProxyEnabled,
                i.DomainName,
                i.LastError,
                i.DeployedAtUtc,
                i.CreatedAt
            })
            .ToListAsync(ct);

        return McpJson.Serialize(new { count = apps.Count, apps });
    }

    [McpServerTool(Name = "get_docker_app", ReadOnly = true, Idempotent = true)]
    [Description("Gets details and live container status for a deployed Docker app stack. Secret environment variables are masked.")]
    public async Task<string> GetDockerAppAsync(
        [Description("The Docker app instance GUID.")] Guid appId,
        CancellationToken ct = default)
    {
        _user.RequireAuthenticated();

        var app = await _db.DockerAppInstances
            .AsNoTracking()
            .Include(i => i.Project)
            .Include(i => i.DockerHostNode)
            .Include(i => i.Template).ThenInclude(t => t!.Variables)
            .Include(i => i.Jobs.OrderByDescending(j => j.CreatedAt).Take(10))
            .FirstOrDefaultAsync(i => i.Id == appId && i.Status != DockerAppStatus.Deleted, ct);

        if (app == null)
            throw new McpException($"Docker app '{appId}' was not found.");

        if (!await _user.HasProjectRoleAsync(_db, app.ProjectId, ProjectRole.Viewer, ct))
            throw new McpException($"You do not have permission to view Docker app '{appId}'.");

        var live = await _dockerApps.SyncInstanceStatusAsync(appId, ct);
        var envVars = MaskSecrets(app, _dockerApps.DecryptEnvVars(app));

        return McpJson.Serialize(new
        {
            app.Id,
            app.Name,
            app.StackSlug,
            Status = app.Status.ToString(),
            app.ProjectId,
            ProjectName = app.Project.Name,
            HostName = app.DockerHostNode.Name,
            EnvVars = envVars,
            app.AssignedPortsJson,
            app.ProxyEnabled,
            app.DomainName,
            app.LastError,
            LiveStack = live,
            RecentJobs = app.Jobs.Select(j => new
            {
                j.Id,
                Action = j.Action.ToString(),
                Status = j.Status.ToString(),
                j.ErrorMessage,
                j.CreatedAt,
                j.CompletedAt
            })
        });
    }

    [McpServerTool(Name = "deploy_docker_app", Destructive = false)]
    [Description("Deploys a Docker Compose app from a catalog template or custom Compose YAML onto a Docker host within a project.")]
    public async Task<string> DeployDockerAppAsync(
        [Description("Project GUID (requires Operator role or Admin).")] Guid projectId,
        [Description("Docker host node GUID from list_docker_hosts.")] Guid dockerHostNodeId,
        [Description("Display name for the app instance.")] string name,
        [Description("Catalog template GUID from list_docker_catalog (omit if providing customComposeYaml).")] Guid? templateId = null,
        [Description("Custom docker-compose.yml content (required if templateId is omitted).")] string? customComposeYaml = null,
        [Description("Optional environment variable overrides as key/value pairs.")] Dictionary<string, string>? envVars = null,
        [Description("Optional reverse proxy toggle (default false).")] bool proxyEnabled = false,
        [Description("Optional public domain name when proxyEnabled is true.")] string? domainName = null,
        [Description("Optional custom stack slug.")] string? stackSlug = null,
        CancellationToken ct = default)
    {
        _user.RequireWrite();
        if (!await _user.HasProjectRoleAsync(_db, projectId, ProjectRole.Operator, ct))
            throw new McpException("Project Operator role or Admin is required to deploy Docker apps.");

        if (!templateId.HasValue && string.IsNullOrWhiteSpace(customComposeYaml))
            throw new McpException("Either templateId or customComposeYaml must be provided.");

        var allowedHosts = await _dockerApps.GetAccessibleDockerHostsAsync(_user.UserId, _user.IsAdmin, ct);
        if (allowedHosts.All(h => h.Id != dockerHostNodeId))
            throw new McpException($"Docker host '{dockerHostNodeId}' is not accessible.");

        var request = new DeployDockerAppRequest
        {
            ProjectId = projectId,
            DockerHostNodeId = dockerHostNodeId,
            TemplateId = templateId,
            Name = name,
            StackSlug = stackSlug,
            CustomComposeYaml = customComposeYaml,
            EnvVars = envVars ?? new Dictionary<string, string>(),
            ProxyEnabled = proxyEnabled,
            DomainName = domainName
        };

        var instance = await _dockerApps.DeployAppAsync(request, _user.UserId, ct);
        return McpJson.Serialize(new
        {
            instance.Id,
            instance.Name,
            instance.StackSlug,
            Status = instance.Status.ToString(),
            instance.LastError
        });
    }

    [McpServerTool(Name = "docker_app_action", Destructive = true)]
    [Description("Executes a lifecycle action on a deployed Docker app stack (Start, Stop, Restart, or Upgrade).")]
    public async Task<string> ExecuteDockerAppActionAsync(
        [Description("The Docker app instance GUID.")] Guid appId,
        [Description("Action to run: Start, Stop, Restart, or Upgrade.")] string action,
        CancellationToken ct = default)
    {
        _user.RequireWrite();

        if (!Enum.TryParse<DockerAppJobAction>(action, ignoreCase: true, out var parsedAction)
            || parsedAction is DockerAppJobAction.Deploy or DockerAppJobAction.ApplyConfig or DockerAppJobAction.Uninstall)
        {
            throw new McpException($"Invalid Docker app action '{action}'. Valid actions: Start, Stop, Restart, Upgrade.");
        }

        var app = await _db.DockerAppInstances.AsNoTracking().FirstOrDefaultAsync(i => i.Id == appId && i.Status != DockerAppStatus.Deleted, ct);
        if (app == null)
            throw new McpException($"Docker app '{appId}' was not found.");

        if (!await _user.HasProjectRoleAsync(_db, app.ProjectId, ProjectRole.Operator, ct))
            throw new McpException("Project Operator role or Admin is required to run Docker app actions.");

        var result = await _dockerApps.ExecuteActionAsync(appId, parsedAction, _user.UserId, ct);
        if (!result.Success)
            throw new McpException(result.ErrorMessage ?? $"Docker app action '{parsedAction}' failed.");

        return McpJson.Serialize(result);
    }

    [McpServerTool(Name = "get_docker_app_logs", ReadOnly = true, Idempotent = true)]
    [Description("Fetches recent container logs from a deployed Docker app stack.")]
    public async Task<string> GetDockerAppLogsAsync(
        [Description("The Docker app instance GUID.")] Guid appId,
        [Description("Optional compose service name to filter logs.")] string? service = null,
        [Description("Number of log lines to fetch (1-1000, default 200).")] int tail = 200,
        CancellationToken ct = default)
    {
        _user.RequireAuthenticated();

        var app = await _db.DockerAppInstances.AsNoTracking().FirstOrDefaultAsync(i => i.Id == appId && i.Status != DockerAppStatus.Deleted, ct);
        if (app == null)
            throw new McpException($"Docker app '{appId}' was not found.");

        if (!await _user.HasProjectRoleAsync(_db, app.ProjectId, ProjectRole.Viewer, ct))
            throw new McpException($"You do not have permission to read logs for Docker app '{appId}'.");

        var clampedTail = Math.Clamp(tail, 1, 1000);
        var logs = await _dockerApps.GetLogsAsync(appId, service, clampedTail, ct);
        return McpJson.Serialize(logs);
    }

    [McpServerTool(Name = "uninstall_docker_app", Destructive = true)]
    [Description("Uninstalls a Docker app stack and removes its containers. Requires Project Admin or System Admin role.")]
    public async Task<string> UninstallDockerAppAsync(
        [Description("The Docker app instance GUID.")] Guid appId,
        [Description("Whether to also delete named Docker volumes (default false).")] bool removeVolumes = false,
        CancellationToken ct = default)
    {
        _user.RequireWrite();

        var app = await _db.DockerAppInstances.AsNoTracking().FirstOrDefaultAsync(i => i.Id == appId && i.Status != DockerAppStatus.Deleted, ct);
        if (app == null)
            throw new McpException($"Docker app '{appId}' was not found.");

        if (!await _user.HasProjectRoleAsync(_db, app.ProjectId, ProjectRole.Admin, ct))
            throw new McpException("Project Admin or System Admin role is required to uninstall Docker apps.");

        var result = await _dockerApps.UninstallAppAsync(appId, removeVolumes, _user.UserId, ct);
        if (!result.Success)
            throw new McpException(result.ErrorMessage ?? "Failed to uninstall Docker app.");

        return McpJson.Serialize(result);
    }

    private static Dictionary<string, string> MaskSecrets(DockerAppInstance app, Dictionary<string, string> raw)
    {
        var secretKeys = app.Template?.Variables
            .Where(v => v.Type == DockerAppVariableType.Secret)
            .Select(v => v.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        return raw.ToDictionary(
            kv => kv.Key,
            kv => secretKeys.Contains(kv.Key) && !string.IsNullOrEmpty(kv.Value) ? "••••••••" : kv.Value);
    }
}
