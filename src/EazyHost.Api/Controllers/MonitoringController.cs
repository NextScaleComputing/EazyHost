using System.Security.Claims;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EazyHost.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class MonitoringController : ControllerBase
{
    private readonly IHealthMonitorService _monitor;

    public MonitoringController(IHealthMonitorService monitor)
    {
        _monitor = monitor;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
    private bool IsAdmin => User.IsInRole(DbSeeder.AdminRole);

    /// <summary>
    /// Admin-only infrastructure health overview including node sparklines and active incidents.
    /// </summary>
    [HttpGet("overview")]
    [Authorize(Roles = DbSeeder.AdminRole)]
    public async Task<IActionResult> GetOverview(CancellationToken ct)
    {
        var overview = await _monitor.GetOverviewAsync(ct);
        return Ok(overview);
    }

    /// <summary>
    /// Admin-only list of active nodes with health status, 24h uptime, and sparkline points.
    /// </summary>
    [HttpGet("nodes")]
    [Authorize(Roles = DbSeeder.AdminRole)]
    public async Task<IActionResult> GetNodes([FromQuery] int hours = 24, CancellationToken ct = default)
    {
        var nodes = await _monitor.GetNodeHealthSummariesAsync(hours, ct);
        return Ok(nodes);
    }

    /// <summary>
    /// Lists alert incidents scoped to the caller (Admins see all; regular users see own/shared VM incidents).
    /// </summary>
    [HttpGet("incidents")]
    public async Task<IActionResult> GetIncidents(
        [FromQuery] AlertIncidentStatus? status = null,
        [FromQuery] int take = 100,
        CancellationToken ct = default)
    {
        var incidents = await _monitor.GetIncidentsForUserAsync(UserId, IsAdmin, status, take, ct);
        return Ok(incidents);
    }

    /// <summary>
    /// Returns the active (Open + Acknowledged) incident count scoped to the caller.
    /// </summary>
    [HttpGet("incidents/active-count")]
    public async Task<IActionResult> GetActiveIncidentCount(CancellationToken ct)
    {
        var count = await _monitor.GetActiveIncidentCountForUserAsync(UserId, IsAdmin, ct);
        return Ok(new { activeCount = count });
    }
}
