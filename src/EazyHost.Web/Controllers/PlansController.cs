using EazyHost.Core.Entities;
using EazyHost.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
public class PlansController : Controller
{
    private readonly EazyHostDbContext _db;

    public PlansController(EazyHostDbContext db)
    {
        _db = db;
    }

    [HttpGet("/Plans")]
    [HttpGet("/Admin/Plans")]
    public async Task<IActionResult> Plans()
    {
        var plans = await _db.VmPlans.OrderBy(p => p.SortOrder).ThenBy(p => p.Id).ToListAsync();
        return View("~/Views/Admin/Plans.cshtml", plans);
    }

    [HttpPost("/Plans/Create")]
    [HttpPost("/Admin/CreatePlan")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreatePlan(VmPlan plan)
    {
        if (string.IsNullOrWhiteSpace(plan.Name) || string.IsNullOrWhiteSpace(plan.Slug))
        {
            TempData["Error"] = "Profile Name and Slug are required.";
            return RedirectToAction(nameof(Plans));
        }

        plan.Slug = plan.Slug.Trim().ToLowerInvariant();
        plan.MonthlyPrice = 0m;
        plan.IsActive = true;
        _db.VmPlans.Add(plan);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Created VM profile '{plan.Name}'.";
        return RedirectToAction(nameof(Plans));
    }

    [HttpPost("/Plans/Edit")]
    [HttpPost("/Admin/EditPlan")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditPlan(Guid id, string name, string slug, int cpuCores, int memoryMb, int diskGb, string? description)
    {
        var plan = await _db.VmPlans.FindAsync(id);
        if (plan == null) return RedirectToAction(nameof(Plans));

        if (!string.IsNullOrWhiteSpace(name)) plan.Name = name.Trim();
        if (!string.IsNullOrWhiteSpace(slug)) plan.Slug = slug.Trim().ToLowerInvariant();
        if (cpuCores > 0) plan.CpuCores = cpuCores;
        if (memoryMb >= 512) plan.MemoryMb = memoryMb;
        if (diskGb >= 10) plan.DiskGb = diskGb;
        plan.Description = description?.Trim() ?? string.Empty;

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Updated VM profile '{plan.Name}'.";
        return RedirectToAction(nameof(Plans));
    }

    [HttpPost("/Plans/Toggle")]
    [HttpPost("/Admin/TogglePlan")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TogglePlan(Guid id)
    {
        var plan = await _db.VmPlans.FindAsync(id);
        if (plan != null)
        {
            plan.IsActive = !plan.IsActive;
            await _db.SaveChangesAsync();
        }
        return RedirectToAction(nameof(Plans));
    }
}
