using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
[Route("AlertSettings")]
public class AlertSettingsController : Controller
{
    private readonly IAlertManagementService _alerts;
    private readonly IOptions<MonitoringOptions> _options;

    public AlertSettingsController(IAlertManagementService alerts, IOptions<MonitoringOptions> options)
    {
        _alerts = alerts;
        _options = options;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var model = new AlertSettingsViewModel
        {
            Rules = await _alerts.GetRulesAsync(ct),
            Channels = await _alerts.GetChannelsAsync(ct),
            Options = _options.Value
        };

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("Settings", "/Nodes"),
            new("Alerts & Channels")
        };

        return View(model);
    }

    [HttpPost("Rules/Update")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateRule([FromForm] AlertRuleFormModel model, CancellationToken ct)
    {
        var result = await _alerts.UpdateRuleAsync(model, ct);
        if (result.Success)
            TempData["Success"] = $"Alert rule '{result.Data!.Name}' updated.";
        else
            TempData["Error"] = result.Error ?? "Failed to update alert rule.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Rules/Toggle/{id:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleRule(Guid id, CancellationToken ct)
    {
        var result = await _alerts.ToggleRuleAsync(id, ct);
        if (result.Success)
            TempData["Success"] = "Alert rule status updated.";
        else
            TempData["Error"] = result.Error ?? "Failed to toggle alert rule.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Channels/Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateChannel([FromForm] AlertChannelFormModel model, CancellationToken ct)
    {
        var result = await _alerts.CreateChannelAsync(model, ct);
        if (result.Success)
            TempData["Success"] = $"Notification channel '{result.Data!.Name}' added.";
        else
            TempData["Error"] = result.Error ?? "Failed to add notification channel.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Channels/Update")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateChannel([FromForm] AlertChannelFormModel model, CancellationToken ct)
    {
        if (!model.Id.HasValue)
        {
            TempData["Error"] = "Missing channel ID.";
            return RedirectToAction(nameof(Index));
        }

        var result = await _alerts.UpdateChannelAsync(model.Id.Value, model, ct);
        if (result.Success)
            TempData["Success"] = $"Notification channel '{result.Data!.Name}' updated.";
        else
            TempData["Error"] = result.Error ?? "Failed to update notification channel.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Channels/Toggle/{id:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleChannel(Guid id, CancellationToken ct)
    {
        var result = await _alerts.ToggleChannelAsync(id, ct);
        if (result.Success)
            TempData["Success"] = "Notification channel status updated.";
        else
            TempData["Error"] = result.Error ?? "Failed to toggle channel.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Channels/Delete/{id:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteChannel(Guid id, CancellationToken ct)
    {
        var result = await _alerts.DeleteChannelAsync(id, ct);
        if (result.Success)
            TempData["Success"] = "Notification channel deleted.";
        else
            TempData["Error"] = result.Error ?? "Failed to delete channel.";

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Channels/Test/{id:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TestChannel(Guid id, CancellationToken ct)
    {
        var result = await _alerts.TestChannelAsync(id, ct);
        if (result.Success)
            TempData["Success"] = "Test alert notification delivered successfully.";
        else
            TempData["Error"] = $"Test notification failed: {result.Error}";

        return RedirectToAction(nameof(Index));
    }
}
