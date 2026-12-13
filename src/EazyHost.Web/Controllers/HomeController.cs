using System.Diagnostics;
using EazyHost.Core.Entities;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

public class HomeController : Controller
{
    private readonly EazyHostDbContext _db;

    public HomeController(EazyHostDbContext db)
    {
        _db = db;
    }

    public async Task<IActionResult> Index()
    {
        var plans = await _db.VmPlans
            .Where(p => p.IsActive)
            .OrderBy(p => p.SortOrder)
            .ToListAsync();

        var templates = await _db.OsTemplates
            .Where(t => t.IsActive)
            .OrderBy(t => t.SortOrder)
            .ToListAsync();

        ViewBag.Templates = templates;
        return View(plans);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
