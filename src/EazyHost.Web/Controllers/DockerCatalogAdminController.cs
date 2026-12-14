using System.Text.Json;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using EazyHost.Infrastructure.Services;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
public class DockerCatalogAdminController : Controller
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private readonly EazyHostDbContext _db;
    private readonly IDockerAppService _dockerApps;
    private readonly ISecretProtector _protector;

    public DockerCatalogAdminController(EazyHostDbContext db, IDockerAppService dockerApps, ISecretProtector protector)
    {
        _db = db;
        _dockerApps = dockerApps;
        _protector = protector;
    }

    [HttpGet("/DockerCatalog")]
    public async Task<IActionResult> Index()
    {
        ViewData["Breadcrumbs"] = new List<BreadcrumbItem> { new("Docker Catalog") };
        var templates = await _db.DockerAppTemplates
            .Include(t => t.Variables.OrderBy(v => v.SortOrder))
            .Include(t => t.DefaultRegistry)
            .Include(t => t.Instances)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .ToListAsync();

        var registries = await _db.DockerRegistries.Where(r => r.IsActive).OrderBy(r => r.Name).ToListAsync();
        ViewBag.Registries = registries;
        return View(templates);
    }

    [HttpPost("/DockerCatalog/ParseCompose")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ParseCompose([FromBody] ParseComposeInput input, CancellationToken ct)
    {
        try
        {
            var result = !string.IsNullOrWhiteSpace(input.SourceUrl)
                ? await _dockerApps.ImportComposeFromUrlAsync(input.SourceUrl, ct)
                : await _dockerApps.ParseComposeYamlAsync(input.ComposeYaml ?? string.Empty);
            return Json(result);
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("/DockerCatalog/Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(DockerTemplateFormInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || string.IsNullOrWhiteSpace(input.ComposeYaml))
        {
            TempData["Error"] = "Template name and Compose YAML are required.";
            return RedirectToAction(nameof(Index));
        }

        var slug = ComposeHelper.NormalizeSlug(string.IsNullOrWhiteSpace(input.Slug) ? input.Name : input.Slug);
        if (await _db.DockerAppTemplates.AnyAsync(t => t.Slug == slug))
        {
            TempData["Error"] = $"A DockerApp template with slug '{slug}' already exists.";
            return RedirectToAction(nameof(Index));
        }

        var entity = new DockerAppTemplate
        {
            Name = input.Name.Trim(),
            Slug = slug,
            Category = string.IsNullOrWhiteSpace(input.Category) ? "General" : input.Category.Trim(),
            Description = input.Description?.Trim() ?? string.Empty,
            IconKey = string.IsNullOrWhiteSpace(input.IconKey) ? "docker" : input.IconKey.Trim(),
            Version = string.IsNullOrWhiteSpace(input.Version) ? "latest" : input.Version.Trim(),
            ComposeYaml = input.ComposeYaml,
            SourceUrl = string.IsNullOrWhiteSpace(input.SourceUrl) ? null : input.SourceUrl.Trim(),
            DefaultRegistryId = input.DefaultRegistryId,
            SupportsReverseProxy = input.SupportsReverseProxy,
            DefaultServiceName = string.IsNullOrWhiteSpace(input.DefaultServiceName) ? null : input.DefaultServiceName.Trim(),
            DefaultContainerPort = input.DefaultContainerPort,
            SortOrder = input.SortOrder,
            IsActive = true
        };

        ApplyVariablesFromJson(entity, input.VariablesJson);
        _db.DockerAppTemplates.Add(entity);
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Added DockerApp template '{entity.Name}' with {entity.Variables.Count} variable(s).";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/DockerCatalog/Edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(Guid id, DockerTemplateFormInput input)
    {
        var entity = await _db.DockerAppTemplates.Include(t => t.Variables).FirstOrDefaultAsync(t => t.Id == id);
        if (entity == null) return RedirectToAction(nameof(Index));

        if (!string.IsNullOrWhiteSpace(input.Name)) entity.Name = input.Name.Trim();
        entity.Category = string.IsNullOrWhiteSpace(input.Category) ? "General" : input.Category.Trim();
        entity.Description = input.Description?.Trim() ?? string.Empty;
        entity.IconKey = string.IsNullOrWhiteSpace(input.IconKey) ? "docker" : input.IconKey.Trim();
        entity.Version = string.IsNullOrWhiteSpace(input.Version) ? "latest" : input.Version.Trim();
        if (!string.IsNullOrWhiteSpace(input.ComposeYaml)) entity.ComposeYaml = input.ComposeYaml;
        entity.SourceUrl = string.IsNullOrWhiteSpace(input.SourceUrl) ? null : input.SourceUrl.Trim();
        entity.DefaultRegistryId = input.DefaultRegistryId;
        entity.SupportsReverseProxy = input.SupportsReverseProxy;
        entity.DefaultServiceName = string.IsNullOrWhiteSpace(input.DefaultServiceName) ? null : input.DefaultServiceName.Trim();
        entity.DefaultContainerPort = input.DefaultContainerPort;
        entity.SortOrder = input.SortOrder;
        entity.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(input.VariablesJson))
        {
            _db.DockerAppVariables.RemoveRange(entity.Variables);
            entity.Variables.Clear();
            ApplyVariablesFromJson(entity, input.VariablesJson);
        }

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Updated DockerApp template '{entity.Name}'.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/DockerCatalog/Toggle")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Toggle(Guid id)
    {
        var entity = await _db.DockerAppTemplates.FindAsync(id);
        if (entity != null)
        {
            entity.IsActive = !entity.IsActive;
            entity.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/DockerCatalog/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id)
    {
        var entity = await _db.DockerAppTemplates.FindAsync(id);
        if (entity != null)
        {
            _db.DockerAppTemplates.Remove(entity);
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Deleted template '{entity.Name}'.";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("/DockerRegistries")]
    public async Task<IActionResult> Registries()
    {
        ViewData["Breadcrumbs"] = new List<BreadcrumbItem> { new("Container Registries") };
        var regs = await _db.DockerRegistries.OrderBy(r => r.Name).ToListAsync();
        return View(regs);
    }

    [HttpPost("/DockerRegistries/Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateRegistry(string name, string serverUrl, string username, string password, string? description)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(serverUrl) || string.IsNullOrWhiteSpace(username))
        {
            TempData["Error"] = "Name, Registry Server URL, and Username are required.";
            return RedirectToAction(nameof(Registries));
        }

        _db.DockerRegistries.Add(new DockerRegistry
        {
            Name = name.Trim(),
            ServerUrl = serverUrl.Trim(),
            Username = username.Trim(),
            EncryptedPassword = _protector.Protect(password ?? string.Empty),
            Description = description?.Trim(),
            IsActive = true
        });
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Added container registry '{name.Trim()}'.";
        return RedirectToAction(nameof(Registries));
    }

    [HttpPost("/DockerRegistries/Edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditRegistry(Guid id, string name, string serverUrl, string username, string? password, string? description)
    {
        var reg = await _db.DockerRegistries.FindAsync(id);
        if (reg == null) return RedirectToAction(nameof(Registries));

        if (!string.IsNullOrWhiteSpace(name)) reg.Name = name.Trim();
        if (!string.IsNullOrWhiteSpace(serverUrl)) reg.ServerUrl = serverUrl.Trim();
        if (!string.IsNullOrWhiteSpace(username)) reg.Username = username.Trim();
        if (!string.IsNullOrWhiteSpace(password)) reg.EncryptedPassword = _protector.Protect(password);
        reg.Description = description?.Trim();
        reg.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Updated registry '{reg.Name}'.";
        return RedirectToAction(nameof(Registries));
    }

    [HttpPost("/DockerRegistries/Toggle")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleRegistry(Guid id)
    {
        var reg = await _db.DockerRegistries.FindAsync(id);
        if (reg != null)
        {
            reg.IsActive = !reg.IsActive;
            reg.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
        }
        return RedirectToAction(nameof(Registries));
    }

    [HttpPost("/DockerRegistries/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteRegistry(Guid id)
    {
        var reg = await _db.DockerRegistries.FindAsync(id);
        if (reg != null)
        {
            _db.DockerRegistries.Remove(reg);
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Removed registry '{reg.Name}'.";
        }
        return RedirectToAction(nameof(Registries));
    }

    private static void ApplyVariablesFromJson(DockerAppTemplate entity, string? variablesJson)
    {
        if (string.IsNullOrWhiteSpace(variablesJson)) return;
        try
        {
            var items = JsonSerializer.Deserialize<List<VariableInputDto>>(variablesJson, JsonOpts);
            if (items == null) return;
            var order = 1;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in items)
            {
                var key = (v.Key ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(key) || !seen.Add(key)) continue;
                entity.Variables.Add(new DockerAppVariable
                {
                    Key = key,
                    Label = string.IsNullOrWhiteSpace(v.Label) ? key : v.Label.Trim(),
                    Description = v.Description?.Trim(),
                    Type = v.Type,
                    DefaultValue = v.DefaultValue,
                    OptionsJson = v.OptionsJson,
                    IsRequired = v.IsRequired,
                    AutoGenerate = v.AutoGenerate,
                    SortOrder = order++
                });
            }
        }
        catch { }
    }

    public record ParseComposeInput(string? ComposeYaml, string? SourceUrl);

    public sealed class DockerTemplateFormInput
    {
        public string Name { get; set; } = string.Empty;
        public string? Slug { get; set; }
        public string Category { get; set; } = "General";
        public string? Description { get; set; }
        public string IconKey { get; set; } = "docker";
        public string Version { get; set; } = "latest";
        public string ComposeYaml { get; set; } = string.Empty;
        public string? SourceUrl { get; set; }
        public Guid? DefaultRegistryId { get; set; }
        public bool SupportsReverseProxy { get; set; } = true;
        public string? DefaultServiceName { get; set; }
        public int? DefaultContainerPort { get; set; }
        public int SortOrder { get; set; }
        public string? VariablesJson { get; set; }
    }

    public sealed class VariableInputDto
    {
        public string Key { get; set; } = string.Empty;
        public string? Label { get; set; }
        public string? Description { get; set; }
        public DockerAppVariableType Type { get; set; }
        public string? DefaultValue { get; set; }
        public string? OptionsJson { get; set; }
        public bool IsRequired { get; set; } = true;
        public bool AutoGenerate { get; set; }
    }
}

