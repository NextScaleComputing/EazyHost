using System.Security.Claims;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Api.Controllers;

[ApiController]
[Authorize]
public class VmScriptsController : ControllerBase
{
    private readonly EazyHostDbContext _db;
    private readonly IVmScriptService _scripts;

    public VmScriptsController(EazyHostDbContext db, IVmScriptService scripts)
    {
        _db = db;
        _scripts = scripts;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private bool IsAdmin => User.IsInRole(DbSeeder.AdminRole);

    [HttpGet("api/provisioning-scripts")]
    public async Task<IActionResult> ListScripts([FromQuery] bool all = false, CancellationToken ct = default)
    {
        var items = await _scripts.GetScriptsAsync(activeOnly: !(all && IsAdmin), ct);
        return Ok(items.Select(s => new
        {
            s.Id,
            s.Name,
            s.Slug,
            s.Category,
            s.Description,
            s.IconKey,
            s.TimeoutSeconds,
            PostActionType = s.PostActionType.ToString(),
            s.IsActive,
            s.IsSystemSeeded,
            s.SortOrder,
            Variables = VmScriptService.ParseVariables(s.VariablesJson),
            Variants = s.Variants.ToDictionary(v => v.DistroKey, v => v.ScriptBody)
        }));
    }

    [HttpPost("api/provisioning-scripts")]
    [Authorize(Roles = DbSeeder.AdminRole)]
    public async Task<IActionResult> SaveScript([FromBody] SaveVmScriptRequest request, CancellationToken ct = default)
    {
        var res = await _scripts.SaveScriptAsync(request, ct);
        return res.Success ? Ok(new { res.Data!.Id, res.Data.Slug, res.Data.Name }) : BadRequest(new { error = res.Error });
    }

    [HttpPost("api/provisioning-scripts/{id:guid}/reset")]
    [Authorize(Roles = DbSeeder.AdminRole)]
    public async Task<IActionResult> ResetScript(Guid id, CancellationToken ct = default)
    {
        var res = await _scripts.ResetSystemScriptAsync(id, ct);
        return res.Success ? Ok(new { reset = true }) : BadRequest(new { error = res.Error });
    }

    [HttpDelete("api/provisioning-scripts/{id:guid}")]
    [Authorize(Roles = DbSeeder.AdminRole)]
    public async Task<IActionResult> DeleteScript(Guid id, CancellationToken ct = default)
    {
        var res = await _scripts.DeleteScriptAsync(id, ct);
        return res.Success ? Ok(new { deleted = true }) : BadRequest(new { error = res.Error });
    }

    [HttpGet("api/vms/{vmId:guid}/scripts")]
    public async Task<IActionResult> ListExecutions(Guid vmId, CancellationToken ct = default)
    {
        var hasAccess = await _db.VirtualMachines.AnyAsync(v => v.Id == vmId && (
            IsAdmin || v.UserId == UserId ||
            v.Shares.Any(s => s.SharedWithUserId == UserId) ||
            (v.ProjectId != null && v.Project!.Members.Any(m => m.UserId == UserId))), ct);
        if (!hasAccess) return Forbid();

        var list = await _scripts.GetExecutionsAsync(vmId, 30, ct);
        return Ok(list.Select(e => new
        {
            e.Id,
            e.ScriptId,
            e.ScriptNameSnapshot,
            e.DetectedDistro,
            TriggerSource = e.TriggerSource.ToString(),
            Status = e.Status.ToString(),
            e.TargetHost,
            e.SshPort,
            e.SshUsername,
            e.ExitCode,
            e.ErrorMessage,
            e.OutputLog,
            e.CreatedAt,
            e.StartedAt,
            e.CompletedAt
        }));
    }

    [HttpPost("api/vms/{vmId:guid}/scripts/run")]
    public async Task<IActionResult> RunOnVm(Guid vmId, [FromBody] RunVmScriptRequest request, CancellationToken ct = default)
    {
        var res = await _scripts.QueueOnDemandExecutionAsync(UserId, vmId, request, IsAdmin, ct);
        return res.Success
            ? Ok(new { executionId = res.Data!.Id, status = res.Data.Status.ToString() })
            : BadRequest(new { error = res.Error });
    }
}
