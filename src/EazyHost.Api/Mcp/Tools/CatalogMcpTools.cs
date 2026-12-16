using System.ComponentModel;
using EazyHost.Core.Enums;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace EazyHost.Api.Mcp.Tools;

[McpServerToolType]
public sealed class CatalogMcpTools
{
    private readonly EazyHostDbContext _db;
    private readonly IMcpUserContext _user;

    public CatalogMcpTools(EazyHostDbContext db, IMcpUserContext user)
    {
        _db = db;
        _user = user;
    }

    [McpServerTool(Name = "list_vm_plans", ReadOnly = true, Idempotent = true)]
    [Description("Lists available VM hardware plans (CPU cores, RAM, disk size, bandwidth, monthly price).")]
    public async Task<string> ListVmPlansAsync(
        [Description("For admins, include inactive plans (default false).")] bool includeInactive = false,
        CancellationToken ct = default)
    {
        _user.RequireAuthenticated();

        var query = _db.VmPlans.AsNoTracking().AsQueryable();
        if (!includeInactive || !_user.IsAdmin)
            query = query.Where(p => p.IsActive);

        var plans = await query
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Name)
            .Select(p => new
            {
                p.Id,
                p.Name,
                p.Slug,
                p.Description,
                p.CpuCores,
                p.MemoryMb,
                p.DiskGb,
                p.BandwidthGb,
                p.MonthlyPrice,
                p.IsPopular,
                p.IsActive
            })
            .ToListAsync(ct);

        return McpJson.Serialize(new { count = plans.Count, plans });
    }

    [McpServerTool(Name = "list_os_templates", ReadOnly = true, Idempotent = true)]
    [Description("Lists OS templates available for deploying or rebuilding virtual machines.")]
    public async Task<string> ListOsTemplatesAsync(
        [Description("Optional cluster GUID filter.")] Guid? clusterId = null,
        [Description("Optional OS family filter: Linux, Windows, or Other.")] string? osFamily = null,
        [Description("For admins, include disabled templates (default false).")] bool includeDisabled = false,
        CancellationToken ct = default)
    {
        _user.RequireAuthenticated();

        var query = _db.OsTemplates
            .AsNoTracking()
            .Include(t => t.ProxmoxCluster)
            .AsQueryable();

        if (!includeDisabled || !_user.IsAdmin)
            query = query.Where(t => t.IsActive);

        if (clusterId.HasValue)
            query = query.Where(t => t.ProxmoxClusterId == clusterId.Value);

        if (!string.IsNullOrWhiteSpace(osFamily))
        {
            if (!Enum.TryParse<OsFamily>(osFamily, ignoreCase: true, out var parsedFamily))
                throw new McpException($"Invalid OS family '{osFamily}'. Valid values: {string.Join(", ", Enum.GetNames<OsFamily>())}.");
            query = query.Where(t => t.OsFamily == parsedFamily);
        }

        var templates = await query
            .OrderBy(t => t.ProxmoxClusterId)
            .ThenBy(t => t.SortOrder)
            .ThenBy(t => t.Name)
            .Select(t => new
            {
                t.Id,
                t.ProxmoxClusterId,
                ClusterName = t.ProxmoxCluster != null ? t.ProxmoxCluster.Name : null,
                t.Name,
                t.Slug,
                t.Description,
                t.ProxmoxTemplateVmId,
                t.DefaultUsername,
                OsFamily = t.OsFamily.ToString(),
                t.OsVersion,
                t.Edition,
                ProvisioningMethod = t.ProvisioningMethod.ToString(),
                t.MinCpuCores,
                t.MinMemoryMb,
                t.MinDiskGb,
                t.LicenseMonthlyPrice,
                t.IsActive
            })
            .ToListAsync(ct);

        return McpJson.Serialize(new { count = templates.Count, templates });
    }

    [McpServerTool(Name = "list_projects", ReadOnly = true, Idempotent = true)]
    [Description("Lists projects accessible to the caller (all active projects for admins, or projects the user belongs to).")]
    public async Task<string> ListProjectsAsync(CancellationToken ct = default)
    {
        _user.RequireAuthenticated();

        var query = _db.Projects
            .AsNoTracking()
            .Where(p => p.IsActive);

        if (!_user.IsAdmin)
            query = query.Where(p => p.Members.Any(m => m.UserId == _user.UserId));

        var projects = await query
            .OrderBy(p => p.Name)
            .Select(p => new
            {
                p.Id,
                p.Name,
                p.Slug,
                p.Code,
                p.Description,
                VmCount = p.VirtualMachines.Count(v => v.Status != VmStatus.Deleted),
                DockerAppCount = p.DockerAppInstances.Count(a => a.Status != DockerAppStatus.Deleted),
                p.CreatedAt
            })
            .ToListAsync(ct);

        return McpJson.Serialize(new { count = projects.Count, projects });
    }
}
