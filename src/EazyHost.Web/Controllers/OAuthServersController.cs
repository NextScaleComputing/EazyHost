using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
[Route("OAuthServers")]
public class OAuthServersController : Controller
{
    private readonly IOAuthService _oauthService;

    public OAuthServersController(IOAuthService oauthService)
    {
        _oauthService = oauthService;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var servers = await _oauthService.GetAllAsync(ct);
        ViewBag.BaseUrl = $"{Request.Scheme}://{Request.Host}";
        return View(servers);
    }

    [HttpPost("Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([FromForm] OAuthServerFormModel model, CancellationToken ct)
    {
        var (succeeded, server, error) = await _oauthService.CreateAsync(model, ct);
        if (succeeded)
            TempData["Success"] = $"OAuth server '{server!.Name}' added.";
        else
            TempData["Error"] = error ?? "Failed to add OAuth server.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit([FromForm] OAuthServerFormModel model, CancellationToken ct)
    {
        if (!model.Id.HasValue)
        {
            TempData["Error"] = "Missing OAuth server ID.";
            return RedirectToAction(nameof(Index));
        }

        var (succeeded, server, error) = await _oauthService.UpdateAsync(model.Id.Value, model, ct);
        if (succeeded)
            TempData["Success"] = $"OAuth server '{server!.Name}' updated.";
        else
            TempData["Error"] = error ?? "Failed to update OAuth server.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Toggle/{id:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Toggle(Guid id, CancellationToken ct)
    {
        var (succeeded, error) = await _oauthService.ToggleActiveAsync(id, ct);
        if (succeeded)
            TempData["Success"] = "OAuth server status updated.";
        else
            TempData["Error"] = error ?? "Failed to update status.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Delete/{id:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var (succeeded, error) = await _oauthService.DeleteAsync(id, ct);
        if (succeeded)
            TempData["Success"] = "OAuth server deleted.";
        else
            TempData["Error"] = error ?? "Failed to delete OAuth server.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Discover")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Discover([FromForm] string discoveryUrl, CancellationToken ct)
    {
        var result = await _oauthService.DiscoverAsync(discoveryUrl ?? string.Empty, ct);
        return Json(result);
    }
}
