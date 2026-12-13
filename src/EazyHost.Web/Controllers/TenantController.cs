using EazyHost.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EazyHost.Web.Controllers;

[Authorize]
public class TenantController : Controller
{
    private readonly ITenantContext _tenantContext;

    public TenantController(ITenantContext tenantContext)
    {
        _tenantContext = tenantContext;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Switch(int clusterId, string? returnUrl = null)
    {
        var allowed = await _tenantContext.GetAvailableClustersAsync(User);
        var target = allowed.FirstOrDefault(c => c.Id == clusterId);

        if (target == null)
        {
            TempData["Error"] = "You do not have access to the selected cluster tenant.";
            return RedirectToAction("Index", "Vm");
        }

        _tenantContext.SetActiveClusterCookie(target.Id);
        TempData["Success"] = $"Switched workspace to {target.Name}.";

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            if (returnUrl.Contains("/Vm/Details", StringComparison.OrdinalIgnoreCase) ||
                returnUrl.Contains("/Vm/Console", StringComparison.OrdinalIgnoreCase))
                return RedirectToAction("Index", "Vm");

            if (returnUrl.Contains("/Admin/NodeDetails", StringComparison.OrdinalIgnoreCase))
                return RedirectToAction("Nodes", "Admin");

            return LocalRedirect(returnUrl);
        }

        return RedirectToAction("Index", "Vm");
    }
}
