using System.Security.Claims;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EazyHost.Web.Controllers;

[Authorize]
[Route("McpKeys")]
public class McpKeysController : Controller
{
    private readonly IMcpApiKeyService _keyService;
    private readonly IConfiguration _configuration;

    public McpKeysController(IMcpApiKeyService keyService, IConfiguration configuration)
    {
        _keyService = keyService;
        _configuration = configuration;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
    private bool IsAdmin => User.IsInRole(DbSeeder.AdminRole);

    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] string? view = null, CancellationToken ct = default)
    {
        var showAll = IsAdmin && string.Equals(view, "all", StringComparison.OrdinalIgnoreCase);
        var keys = await _keyService.ListAsync(UserId, includeAllForAdmin: showAll, ct);

        ViewData["Title"] = "MCP API Keys";
        ViewData["Breadcrumbs"] = IsAdmin
            ? new List<BreadcrumbItem> { new("Settings", "/Clusters"), new("MCP API Keys") }
            : new List<BreadcrumbItem> { new("MCP API Keys") };

        ViewBag.ShowAll = showAll;
        ViewBag.IsAdmin = IsAdmin;
        ViewBag.McpEndpointUrl = ResolveMcpEndpointUrl();
        return View(keys);
    }

    [HttpPost("Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([FromForm] CreateMcpApiKeyRequest model, [FromForm] string? returnView = null, CancellationToken ct = default)
    {
        var res = await _keyService.CreateAsync(UserId, IsAdmin, model, ct);
        if (res.Success && res.Data != null)
        {
            TempData["NewMcpApiKey"] = res.Data.PlaintextKey;
            TempData["NewMcpApiKeyName"] = res.Data.Key.Name;
            TempData["Success"] = $"MCP API key '{res.Data.Key.Name}' created. Copy it now—it will not be shown again.";
        }
        else
        {
            TempData["Error"] = res.Error ?? "Failed to create MCP API key.";
        }

        return RedirectToAction(nameof(Index), new { view = returnView });
    }

    [HttpPost("Revoke/{id:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Revoke(Guid id, [FromForm] string? returnView = null, CancellationToken ct = default)
    {
        var res = await _keyService.RevokeAsync(id, UserId, IsAdmin, ct);
        if (res.Success)
            TempData["Success"] = "MCP API key revoked.";
        else
            TempData["Error"] = res.Error ?? "Failed to revoke MCP API key.";

        return RedirectToAction(nameof(Index), new { view = returnView });
    }

    [HttpPost("Delete/{id:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, [FromForm] string? returnView = null, CancellationToken ct = default)
    {
        var res = await _keyService.DeleteAsync(id, UserId, IsAdmin, ct);
        if (res.Success)
            TempData["Success"] = "MCP API key deleted.";
        else
            TempData["Error"] = res.Error ?? "Failed to delete MCP API key.";

        return RedirectToAction(nameof(Index), new { view = returnView });
    }

    private string ResolveMcpEndpointUrl()
    {
        var configured = _configuration["Mcp:PublicUrl"];
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim();

        var host = string.IsNullOrWhiteSpace(Request.Host.Host) ? "localhost" : Request.Host.Host;
        return $"{Request.Scheme}://{host}:5095/mcp";
    }
}
