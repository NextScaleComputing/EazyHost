using EazyHost.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class CatalogController : ControllerBase
{
    private readonly EazyHostDbContext _db;

    public CatalogController(EazyHostDbContext db)
    {
        _db = db;
    }

    [HttpGet("profiles")]
    public async Task<IActionResult> GetProfiles()
    {
        var profiles = await _db.VmPlans
            .Where(p => p.IsActive)
            .OrderBy(p => p.SortOrder)
            .Select(p => new { p.Id, p.Name, p.Slug, p.Description, p.CpuCores, p.MemoryMb, p.DiskGb })
            .ToListAsync();
        return Ok(profiles);
    }

    [HttpGet("templates")]
    public async Task<IActionResult> GetTemplates()
    {
        var templates = await _db.OsTemplates
            .Where(t => t.IsActive)
            .OrderBy(t => t.SortOrder)
            .ToListAsync();
        return Ok(templates);
    }
}
