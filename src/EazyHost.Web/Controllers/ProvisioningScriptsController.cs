using System.Text.Json;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
public class ProvisioningScriptsController : Controller
{
    private readonly IVmScriptService _scripts;

    public ProvisioningScriptsController(IVmScriptService scripts)
    {
        _scripts = scripts;
    }

    [HttpGet("/ProvisioningScripts")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var list = await _scripts.GetScriptsAsync(activeOnly: false, ct);
        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("Infrastructure", "/Dashboard"),
            new("Provisioning Scripts")
        };
        return View(list);
    }

    [HttpPost("/ProvisioningScripts/Save")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(
        Guid? id,
        string name,
        string? slug,
        string? category,
        string? description,
        string? iconKey,
        int timeoutSeconds,
        VmScriptPostActionType postActionType,
        bool isActive,
        int sortOrder,
        string? variablesJson,
        string? ubuntuScript,
        string? debianScript,
        string? almalinuxScript,
        string? rockyScript,
        string? defaultScript,
        CancellationToken ct)
    {
        var vars = ParseVariables(variablesJson);
        var req = new SaveVmScriptRequest
        {
            Id = id,
            Name = name,
            Slug = slug ?? string.Empty,
            Category = category ?? "Runtime",
            Description = description ?? string.Empty,
            IconKey = iconKey ?? "docker",
            TimeoutSeconds = timeoutSeconds <= 0 ? 600 : timeoutSeconds,
            PostActionType = postActionType,
            IsActive = isActive,
            SortOrder = sortOrder,
            Variables = vars,
            Variants = new Dictionary<string, string>
            {
                ["ubuntu"] = ubuntuScript ?? string.Empty,
                ["debian"] = debianScript ?? string.Empty,
                ["almalinux"] = almalinuxScript ?? string.Empty,
                ["rocky"] = rockyScript ?? string.Empty,
                ["default"] = defaultScript ?? string.Empty
            }
        };

        var result = await _scripts.SaveScriptAsync(req, ct);
        TempData[result.Success ? "Success" : "Error"] = result.Success
            ? $"Saved provisioning script '{result.Data!.Name}'."
            : result.Error!;

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/ProvisioningScripts/Toggle")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Toggle(Guid id, CancellationToken ct)
    {
        var result = await _scripts.ToggleScriptAsync(id, ct);
        TempData[result.Success ? "Success" : "Error"] = result.Success
            ? "Updated script status."
            : result.Error!;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/ProvisioningScripts/Reset")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reset(Guid id, CancellationToken ct)
    {
        var result = await _scripts.ResetSystemScriptAsync(id, ct);
        TempData[result.Success ? "Success" : "Error"] = result.Success
            ? "Reset built-in script to factory defaults."
            : result.Error!;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/ProvisioningScripts/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _scripts.DeleteScriptAsync(id, ct);
        TempData[result.Success ? "Success" : "Error"] = result.Success
            ? "Deleted provisioning script."
            : result.Error!;
        return RedirectToAction(nameof(Index));
    }

    private static List<VmScriptVariableDefinition> ParseVariables(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            return JsonSerializer.Deserialize<List<VmScriptVariableDefinition>>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? new();
        }
        catch
        {
            return new();
        }
    }
}
