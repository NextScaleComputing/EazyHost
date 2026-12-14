using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using EazyHost.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/docker-catalog")]
public class DockerCatalogController : ControllerBase
{
    private readonly EazyHostDbContext _db;
    private readonly IDockerAppService _dockerApps;
    private readonly ISecretProtector _protector;

    public DockerCatalogController(EazyHostDbContext db, IDockerAppService dockerApps, ISecretProtector protector)
    {
        _db = db;
        _dockerApps = dockerApps;
        _protector = protector;
    }

    [HttpGet("templates")]
    public async Task<IActionResult> GetTemplates([FromQuery] string? category = null, [FromQuery] bool includeInactive = false)
    {
        var query = _db.DockerAppTemplates
            .Include(t => t.Variables.OrderBy(v => v.SortOrder))
            .AsQueryable();

        if (!includeInactive || !User.IsInRole(DbSeeder.AdminRole))
            query = query.Where(t => t.IsActive);

        if (!string.IsNullOrWhiteSpace(category))
            query = query.Where(t => t.Category == category);

        var items = await query.OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new
            {
                t.Id, t.Name, t.Slug, t.Category, t.Description, t.IconKey, t.IconUrl,
                t.Version, t.ComposeYaml, t.SourceUrl, t.DefaultRegistryId,
                t.SupportsReverseProxy, t.DefaultServiceName, t.DefaultContainerPort,
                t.IsActive, t.SortOrder,
                Variables = t.Variables.OrderBy(v => v.SortOrder).Select(v => new
                {
                    v.Id, v.Key, v.Label, v.Description, v.Type, v.DefaultValue,
                    v.OptionsJson, v.IsRequired, v.AutoGenerate, v.SortOrder
                })
            })
            .ToListAsync();

        return Ok(items);
    }

    [HttpGet("templates/{id:guid}")]
    public async Task<IActionResult> GetTemplate(Guid id)
    {
        var t = await _db.DockerAppTemplates
            .Include(x => x.Variables.OrderBy(v => v.SortOrder))
            .FirstOrDefaultAsync(x => x.Id == id);
        if (t == null || (!t.IsActive && !User.IsInRole(DbSeeder.AdminRole))) return NotFound();

        return Ok(new
        {
            t.Id, t.Name, t.Slug, t.Category, t.Description, t.IconKey, t.IconUrl,
            t.Version, t.ComposeYaml, t.SourceUrl, t.DefaultRegistryId,
            t.SupportsReverseProxy, t.DefaultServiceName, t.DefaultContainerPort,
            t.IsActive, t.SortOrder,
            Variables = t.Variables.OrderBy(v => v.SortOrder).Select(v => new
            {
                v.Id, v.Key, v.Label, v.Description, v.Type, v.DefaultValue,
                v.OptionsJson, v.IsRequired, v.AutoGenerate, v.SortOrder
            })
        });
    }

    [Authorize(Roles = DbSeeder.AdminRole)]
    [HttpPost("parse-compose")]
    public async Task<IActionResult> ParseCompose([FromBody] ParseComposeRequest req, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(req.SourceUrl))
            return Ok(await _dockerApps.ImportComposeFromUrlAsync(req.SourceUrl, ct));

        return Ok(await _dockerApps.ParseComposeYamlAsync(req.ComposeYaml ?? string.Empty));
    }

    [Authorize(Roles = DbSeeder.AdminRole)]
    [HttpPost("templates")]
    public async Task<IActionResult> CreateTemplate([FromBody] SaveTemplateRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name) || string.IsNullOrWhiteSpace(req.ComposeYaml))
            return BadRequest(new { error = "Name and ComposeYaml are required." });

        var slug = ComposeHelper.NormalizeSlug(string.IsNullOrWhiteSpace(req.Slug) ? req.Name : req.Slug);
        if (await _db.DockerAppTemplates.AnyAsync(t => t.Slug == slug))
            return Conflict(new { error = $"Template slug '{slug}' already exists." });

        var entity = new DockerAppTemplate
        {
            Name = req.Name.Trim(),
            Slug = slug,
            Category = string.IsNullOrWhiteSpace(req.Category) ? "General" : req.Category.Trim(),
            Description = req.Description?.Trim() ?? string.Empty,
            IconKey = string.IsNullOrWhiteSpace(req.IconKey) ? "docker" : req.IconKey.Trim(),
            IconUrl = string.IsNullOrWhiteSpace(req.IconUrl) ? null : req.IconUrl.Trim(),
            Version = string.IsNullOrWhiteSpace(req.Version) ? "latest" : req.Version.Trim(),
            ComposeYaml = req.ComposeYaml,
            SourceUrl = string.IsNullOrWhiteSpace(req.SourceUrl) ? null : req.SourceUrl.Trim(),
            DefaultRegistryId = req.DefaultRegistryId,
            SupportsReverseProxy = req.SupportsReverseProxy,
            DefaultServiceName = string.IsNullOrWhiteSpace(req.DefaultServiceName) ? null : req.DefaultServiceName.Trim(),
            DefaultContainerPort = req.DefaultContainerPort,
            IsActive = req.IsActive,
            SortOrder = req.SortOrder
        };

        ReplaceVariables(entity, req.Variables);
        _db.DockerAppTemplates.Add(entity);
        await _db.SaveChangesAsync();
        return CreatedAtAction(nameof(GetTemplate), new { id = entity.Id }, new { entity.Id, entity.Slug });
    }

    [Authorize(Roles = DbSeeder.AdminRole)]
    [HttpPut("templates/{id:guid}")]
    public async Task<IActionResult> UpdateTemplate(Guid id, [FromBody] SaveTemplateRequest req)
    {
        var entity = await _db.DockerAppTemplates.Include(t => t.Variables).FirstOrDefaultAsync(t => t.Id == id);
        if (entity == null) return NotFound();

        entity.Name = req.Name.Trim();
        entity.Category = string.IsNullOrWhiteSpace(req.Category) ? "General" : req.Category.Trim();
        entity.Description = req.Description?.Trim() ?? string.Empty;
        entity.IconKey = string.IsNullOrWhiteSpace(req.IconKey) ? "docker" : req.IconKey.Trim();
        entity.IconUrl = string.IsNullOrWhiteSpace(req.IconUrl) ? null : req.IconUrl.Trim();
        entity.Version = string.IsNullOrWhiteSpace(req.Version) ? "latest" : req.Version.Trim();
        entity.ComposeYaml = req.ComposeYaml;
        entity.SourceUrl = string.IsNullOrWhiteSpace(req.SourceUrl) ? null : req.SourceUrl.Trim();
        entity.DefaultRegistryId = req.DefaultRegistryId;
        entity.SupportsReverseProxy = req.SupportsReverseProxy;
        entity.DefaultServiceName = string.IsNullOrWhiteSpace(req.DefaultServiceName) ? null : req.DefaultServiceName.Trim();
        entity.DefaultContainerPort = req.DefaultContainerPort;
        entity.IsActive = req.IsActive;
        entity.SortOrder = req.SortOrder;
        entity.UpdatedAt = DateTime.UtcNow;

        _db.DockerAppVariables.RemoveRange(entity.Variables);
        ReplaceVariables(entity, req.Variables);
        await _db.SaveChangesAsync();
        return Ok(new { entity.Id, entity.Slug });
    }

    [Authorize(Roles = DbSeeder.AdminRole)]
    [HttpDelete("templates/{id:guid}")]
    public async Task<IActionResult> DeleteTemplate(Guid id)
    {
        var entity = await _db.DockerAppTemplates.FindAsync(id);
        if (entity == null) return NotFound();
        _db.DockerAppTemplates.Remove(entity);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Roles = DbSeeder.AdminRole)]
    [HttpGet("registries")]
    public async Task<IActionResult> GetRegistries()
    {
        var regs = await _db.DockerRegistries.OrderBy(r => r.Name)
            .Select(r => new { r.Id, r.Name, r.ServerUrl, r.Username, r.Description, r.IsActive, r.CreatedAt })
            .ToListAsync();
        return Ok(regs);
    }

    [Authorize(Roles = DbSeeder.AdminRole)]
    [HttpPost("registries")]
    public async Task<IActionResult> CreateRegistry([FromBody] SaveRegistryRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name) || string.IsNullOrWhiteSpace(req.ServerUrl) || string.IsNullOrWhiteSpace(req.Username))
            return BadRequest(new { error = "Name, ServerUrl, and Username are required." });

        var reg = new DockerRegistry
        {
            Name = req.Name.Trim(),
            ServerUrl = req.ServerUrl.Trim(),
            Username = req.Username.Trim(),
            EncryptedPassword = _protector.Protect(req.Password ?? string.Empty),
            Description = req.Description?.Trim(),
            IsActive = req.IsActive
        };
        _db.DockerRegistries.Add(reg);
        await _db.SaveChangesAsync();
        return Ok(new { reg.Id, reg.Name, reg.ServerUrl, reg.Username, reg.IsActive });
    }

    [Authorize(Roles = DbSeeder.AdminRole)]
    [HttpDelete("registries/{id:guid}")]
    public async Task<IActionResult> DeleteRegistry(Guid id)
    {
        var reg = await _db.DockerRegistries.FindAsync(id);
        if (reg == null) return NotFound();
        _db.DockerRegistries.Remove(reg);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    private static void ReplaceVariables(DockerAppTemplate entity, List<SaveVariableDto>? variables)
    {
        if (variables == null) return;
        var idx = 1;
        foreach (var v in variables.Where(x => !string.IsNullOrWhiteSpace(x.Key)))
        {
            entity.Variables.Add(new DockerAppVariable
            {
                Key = v.Key.Trim(),
                Label = string.IsNullOrWhiteSpace(v.Label) ? v.Key.Trim() : v.Label.Trim(),
                Description = v.Description?.Trim(),
                Type = v.Type,
                DefaultValue = v.DefaultValue,
                OptionsJson = v.OptionsJson,
                IsRequired = v.IsRequired,
                AutoGenerate = v.AutoGenerate,
                SortOrder = v.SortOrder > 0 ? v.SortOrder : idx++
            });
        }
    }

    public record ParseComposeRequest(string? ComposeYaml, string? SourceUrl);

    public record SaveVariableDto(string Key, string? Label, string? Description, DockerAppVariableType Type, string? DefaultValue, string? OptionsJson, bool IsRequired = true, bool AutoGenerate = false, int SortOrder = 0);

    public record SaveTemplateRequest(
        string Name, string? Slug, string? Category, string? Description, string? IconKey, string? IconUrl,
        string? Version, string ComposeYaml, string? SourceUrl, Guid? DefaultRegistryId,
        bool SupportsReverseProxy = true, string? DefaultServiceName = null, int? DefaultContainerPort = null,
        bool IsActive = true, int SortOrder = 0, List<SaveVariableDto>? Variables = null);

    public record SaveRegistryRequest(string Name, string ServerUrl, string Username, string? Password, string? Description, bool IsActive = true);
}

