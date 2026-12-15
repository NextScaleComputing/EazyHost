using EazyHost.Api.Models;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Api.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
[ApiController]
[Route("api/admin/[controller]")]
public class TemplatesController : ControllerBase
{
    private readonly EazyHostDbContext _db;

    public TemplatesController(EazyHostDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<ActionResult<List<OsTemplateDto>>> GetAll(
        [FromQuery] Guid? clusterId = null,
        [FromQuery] OsFamily? osFamily = null,
        [FromQuery] bool includeDisabled = true,
        CancellationToken ct = default)
    {
        var query = _db.OsTemplates
            .AsNoTracking()
            .Include(t => t.ProxmoxCluster)
            .AsQueryable();

        if (clusterId.HasValue)
            query = query.Where(t => t.ProxmoxClusterId == clusterId.Value);

        if (osFamily.HasValue)
            query = query.Where(t => t.OsFamily == osFamily.Value);

        if (!includeDisabled)
            query = query.Where(t => t.IsActive);

        var items = await query
            .OrderBy(t => t.ProxmoxClusterId)
            .ThenBy(t => t.SortOrder)
            .ThenBy(t => t.Name)
            .ToListAsync(ct);

        return Ok(items.Select(ToDto).ToList());
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<OsTemplateDto>> GetById(Guid id, CancellationToken ct = default)
    {
        var tpl = await _db.OsTemplates
            .AsNoTracking()
            .Include(t => t.ProxmoxCluster)
            .FirstOrDefaultAsync(t => t.Id == id, ct);

        return tpl == null ? NotFound() : Ok(ToDto(tpl));
    }

    [HttpPost]
    public async Task<ActionResult<OsTemplateDto>> Create([FromBody] CreateOsTemplateRequest request, CancellationToken ct = default)
    {
        var clusterId = request.ProxmoxClusterId
            ?? await _db.ProxmoxClusters.OrderBy(c => c.Id).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);

        if (clusterId.HasValue && !await _db.ProxmoxClusters.AnyAsync(c => c.Id == clusterId.Value, ct))
            return BadRequest(new { error = "Selected cluster does not exist." });

        var slug = request.Slug.Trim().ToLowerInvariant();
        if (await _db.OsTemplates.AnyAsync(t => t.ProxmoxClusterId == clusterId && t.Slug == slug, ct))
            return Conflict(new { error = $"A template with slug '{slug}' already exists in this cluster." });

        var now = DateTime.UtcNow;
        var tpl = new OsTemplate
        {
            ProxmoxClusterId = clusterId,
            Name = request.Name.Trim(),
            Slug = slug,
            Description = request.Description?.Trim() ?? string.Empty,
            ProxmoxTemplateVmId = request.ProxmoxTemplateVmId,
            TemplatePath = string.IsNullOrWhiteSpace(request.TemplatePath) ? null : request.TemplatePath.Trim(),
            DefaultUsername = ResolveDefaultUsername(request.DefaultUsername, request.OsFamily),
            IconKey = ResolveIconKey(request.IconKey, request.OsFamily),
            OsFamily = request.OsFamily,
            OsVersion = string.IsNullOrWhiteSpace(request.OsVersion) ? null : request.OsVersion.Trim(),
            Edition = string.IsNullOrWhiteSpace(request.Edition) ? null : request.Edition.Trim(),
            ProvisioningMethod = request.ProvisioningMethod ?? DefaultProvisioningMethod(request.OsFamily),
            MinCpuCores = request.MinCpuCores,
            MinMemoryMb = request.MinMemoryMb,
            MinDiskGb = request.MinDiskGb,
            LicenseMonthlyPrice = request.LicenseMonthlyPrice,
            SortOrder = request.SortOrder,
            IsActive = request.IsActive,
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.OsTemplates.Add(tpl);
        await _db.SaveChangesAsync(ct);

        await _db.Entry(tpl).Reference(t => t.ProxmoxCluster).LoadAsync(ct);
        return CreatedAtAction(nameof(GetById), new { id = tpl.Id }, ToDto(tpl));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<OsTemplateDto>> Update(Guid id, [FromBody] UpdateOsTemplateRequest request, CancellationToken ct = default)
    {
        var tpl = await _db.OsTemplates
            .Include(t => t.ProxmoxCluster)
            .FirstOrDefaultAsync(t => t.Id == id, ct);

        if (tpl == null) return NotFound();

        var clusterId = request.ProxmoxClusterId ?? tpl.ProxmoxClusterId;
        if (clusterId.HasValue && !await _db.ProxmoxClusters.AnyAsync(c => c.Id == clusterId.Value, ct))
            return BadRequest(new { error = "Selected cluster does not exist." });

        var slug = request.Slug.Trim().ToLowerInvariant();
        if (await _db.OsTemplates.AnyAsync(t => t.Id != id && t.ProxmoxClusterId == clusterId && t.Slug == slug, ct))
            return Conflict(new { error = $"A template with slug '{slug}' already exists in this cluster." });

        tpl.ProxmoxClusterId = clusterId;
        tpl.Name = request.Name.Trim();
        tpl.Slug = slug;
        tpl.Description = request.Description?.Trim() ?? string.Empty;
        tpl.ProxmoxTemplateVmId = request.ProxmoxTemplateVmId;
        tpl.TemplatePath = string.IsNullOrWhiteSpace(request.TemplatePath) ? null : request.TemplatePath.Trim();
        tpl.DefaultUsername = ResolveDefaultUsername(request.DefaultUsername, request.OsFamily);
        tpl.IconKey = ResolveIconKey(request.IconKey, request.OsFamily);
        tpl.OsFamily = request.OsFamily;
        tpl.OsVersion = string.IsNullOrWhiteSpace(request.OsVersion) ? null : request.OsVersion.Trim();
        tpl.Edition = string.IsNullOrWhiteSpace(request.Edition) ? null : request.Edition.Trim();
        tpl.ProvisioningMethod = request.ProvisioningMethod ?? DefaultProvisioningMethod(request.OsFamily);
        tpl.MinCpuCores = request.MinCpuCores;
        tpl.MinMemoryMb = request.MinMemoryMb;
        tpl.MinDiskGb = request.MinDiskGb;
        tpl.LicenseMonthlyPrice = request.LicenseMonthlyPrice;
        tpl.SortOrder = request.SortOrder;
        if (request.IsActive.HasValue)
            tpl.IsActive = request.IsActive.Value;
        tpl.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        await _db.Entry(tpl).Reference(t => t.ProxmoxCluster).LoadAsync(ct);
        return Ok(ToDto(tpl));
    }

    [HttpPatch("{id:guid}/status")]
    public async Task<ActionResult<OsTemplateDto>> SetStatus(Guid id, [FromBody] SetOsTemplateStatusRequest? request = null, CancellationToken ct = default)
    {
        var tpl = await _db.OsTemplates
            .Include(t => t.ProxmoxCluster)
            .FirstOrDefaultAsync(t => t.Id == id, ct);

        if (tpl == null) return NotFound();

        tpl.IsActive = request?.IsActive ?? !tpl.IsActive;
        tpl.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return Ok(ToDto(tpl));
    }

    private static string ResolveDefaultUsername(string? requested, OsFamily osFamily)
    {
        if (!string.IsNullOrWhiteSpace(requested)) return requested.Trim();
        return osFamily == OsFamily.Windows ? "Administrator" : "ubuntu";
    }

    private static string ResolveIconKey(string? requested, OsFamily osFamily)
    {
        if (!string.IsNullOrWhiteSpace(requested)) return requested.Trim().ToLowerInvariant();
        return osFamily == OsFamily.Windows ? "windows" : "linux";
    }

    private static TemplateProvisioningMethod DefaultProvisioningMethod(OsFamily osFamily) =>
        osFamily == OsFamily.Windows
            ? TemplateProvisioningMethod.CloudbaseInit
            : TemplateProvisioningMethod.CloudInit;

    private static OsTemplateDto ToDto(OsTemplate t) => new(
        t.Id,
        t.ProxmoxClusterId,
        t.ProxmoxCluster?.Name,
        t.Name,
        t.Slug,
        t.Description,
        t.ProxmoxTemplateVmId,
        t.TemplatePath,
        t.DefaultUsername,
        t.IconKey,
        t.OsFamily,
        t.OsVersion,
        t.Edition,
        t.ProvisioningMethod,
        t.MinCpuCores,
        t.MinMemoryMb,
        t.MinDiskGb,
        t.LicenseMonthlyPrice,
        t.IsActive,
        t.SortOrder,
        t.CreatedAt,
        t.UpdatedAt);
}
