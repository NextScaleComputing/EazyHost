using System.Security.Claims;
using EazyHost.Api.Models;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class VmsController : ControllerBase
{
    private readonly EazyHostDbContext _db;
    private readonly IVmService _vmService;
    private readonly IProxmoxService _proxmox;

    public VmsController(EazyHostDbContext db, IVmService vmService, IProxmoxService proxmox)
    {
        _db = db;
        _vmService = vmService;
        _proxmox = proxmox;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private bool IsAdmin => User.IsInRole(DbSeeder.AdminRole);

    [HttpGet]
    public async Task<IActionResult> ListVms()
    {
        var owned = await _db.VirtualMachines
            .Where(v => v.UserId == UserId && v.Status != VmStatus.Deleted)
            .OrderByDescending(v => v.CreatedAt)
            .Select(v => new VmSummaryDto(
                v.Id,
                v.ProxmoxVmId,
                v.Hostname,
                v.Status.ToString(),
                v.VmPlan.Name,
                v.VmPlan.CpuCores,
                v.VmPlan.MemoryMb,
                v.VmPlan.DiskGb,
                v.OsTemplate.Name,
                v.ProxmoxNode.NodeName,
                v.AssignedIp != null ? v.AssignedIp.Address : null,
                v.AssignedIp != null ? v.AssignedIp.Gateway : null,
                v.RootUsername,
                v.LastError,
                v.CreatedAt))
            .ToListAsync();

        var sharedWithMe = await _db.VirtualMachineShares
            .Where(s => s.SharedWithUserId == UserId && s.VirtualMachine.Status != VmStatus.Deleted)
            .OrderByDescending(s => s.SharedAt)
            .Select(s => new
            {
                permission = s.Permission.ToString(),
                ownerName = s.VirtualMachine.User.FullName,
                ownerEmail = s.VirtualMachine.User.Email,
                sharedAt = s.SharedAt,
                vm = new VmSummaryDto(
                    s.VirtualMachine.Id,
                    s.VirtualMachine.ProxmoxVmId,
                    s.VirtualMachine.Hostname,
                    s.VirtualMachine.Status.ToString(),
                    s.VirtualMachine.VmPlan.Name,
                    s.VirtualMachine.VmPlan.CpuCores,
                    s.VirtualMachine.VmPlan.MemoryMb,
                    s.VirtualMachine.VmPlan.DiskGb,
                    s.VirtualMachine.OsTemplate.Name,
                    s.VirtualMachine.ProxmoxNode.NodeName,
                    s.VirtualMachine.AssignedIp != null ? s.VirtualMachine.AssignedIp.Address : null,
                    s.VirtualMachine.AssignedIp != null ? s.VirtualMachine.AssignedIp.Gateway : null,
                    s.VirtualMachine.RootUsername,
                    s.VirtualMachine.LastError,
                    s.VirtualMachine.CreatedAt)
            })
            .ToListAsync();

        return Ok(new { owned, sharedWithMe });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetVm(Guid id)
    {
        var vm = await _db.VirtualMachines
            .Include(v => v.User)
            .Include(v => v.VmPlan)
            .Include(v => v.OsTemplate)
            .Include(v => v.AssignedIp)
            .Include(v => v.ProxmoxNode)
            .Include(v => v.Shares).ThenInclude(s => s.SharedWithUser)
            .FirstOrDefaultAsync(v => v.Id == id && (IsAdmin || v.UserId == UserId || v.Shares.Any(s => s.SharedWithUserId == UserId)));

        if (vm == null) return NotFound();

        var isOwnerOrAdmin = IsAdmin || vm.UserId == UserId;
        var myShare = vm.Shares.FirstOrDefault(s => s.SharedWithUserId == UserId);

        var jobs = await _db.ProvisioningJobs
            .Where(j => j.VirtualMachineId == vm.Id)
            .OrderByDescending(j => j.CreatedAt)
            .Take(10)
            .Select(j => new { j.Id, Type = j.JobType.ToString(), Status = j.Status.ToString(), j.ProxmoxUpid, j.ErrorMessage, j.CreatedAt, j.CompletedAt })
            .ToListAsync();

        var summary = new VmSummaryDto(
            vm.Id, vm.ProxmoxVmId, vm.Hostname, vm.Status.ToString(),
            vm.VmPlan.Name, vm.VmPlan.CpuCores, vm.VmPlan.MemoryMb, vm.VmPlan.DiskGb,
            vm.OsTemplate.Name, vm.ProxmoxNode.NodeName,
            vm.AssignedIp?.Address, vm.AssignedIp?.Gateway,
            vm.RootUsername, vm.LastError, vm.CreatedAt);

        var shares = isOwnerOrAdmin
            ? vm.Shares.Select(s => new VmShareDto(s.SharedWithUserId, s.SharedWithUser.Email ?? "", s.SharedWithUser.FullName, s.Permission.ToString(), s.SharedAt)).ToList()
            : new List<VmShareDto>();

        return Ok(new
        {
            vm = summary,
            owner = new { vm.User.FullName, vm.User.Email },
            isOwner = vm.UserId == UserId,
            myPermission = isOwnerOrAdmin ? "Owner" : myShare?.Permission.ToString(),
            shares,
            recentJobs = jobs
        });
    }

    [HttpPost]
    public async Task<IActionResult> DeployVm([FromBody] VmDeployRequest request)
    {
        var res = await _vmService.DeployVmAsync(UserId, request);
        if (!res.Success) return BadRequest(new { error = res.Error });

        return CreatedAtAction(nameof(GetVm), new { id = res.Data!.Id }, new
        {
            id = res.Data.Id,
            hostname = res.Data.Hostname,
            status = res.Data.Status.ToString()
        });
    }

    [HttpGet("{id:guid}/stats")]
    public async Task<IActionResult> GetStats(Guid id)
    {
        var res = await _vmService.GetVmStatsAsync(UserId, id, IsAdmin);
        if (!res.Success) return BadRequest(new { error = res.Error });
        return Ok(res.Data);
    }

    [HttpPost("{id:guid}/power")]
    public async Task<IActionResult> PowerAction(Guid id, [FromBody] PowerActionRequest request)
    {
        var res = await _vmService.PowerActionAsync(UserId, id, request.Action, IsAdmin);
        if (!res.Success) return BadRequest(new { error = res.Error });
        return Ok(new { message = $"Sent '{request.Action}' command." });
    }

    [HttpPost("{id:guid}/rebuild")]
    public async Task<IActionResult> RebuildVm(Guid id, [FromBody] VmRebuildRequest request)
    {
        var res = await _vmService.RebuildVmAsync(UserId, id, request, IsAdmin);
        if (!res.Success) return BadRequest(new { error = res.Error });
        return Ok(new { message = "OS rebuild queued." });
    }

    [HttpPost("{id:guid}/migrate")]
    public async Task<IActionResult> MigrateVm(Guid id, [FromBody] VmMigrateRequest request)
    {
        var res = await _vmService.MigrateVmAsync(UserId, id, request, IsAdmin);
        if (!res.Success) return BadRequest(new { error = res.Error });
        return Ok(new { message = "VM migration queued." });
    }

    [HttpPost("{id:guid}/shares")]
    public async Task<IActionResult> ShareVm(Guid id, [FromBody] ShareVmRequest request)
    {
        var res = await _vmService.ShareVmAsync(UserId, id, request.Email, request.Permission, IsAdmin);
        if (!res.Success) return BadRequest(new { error = res.Error });
        return Ok(new { message = $"Shared with {request.Email} as {request.Permission}." });
    }

    [HttpDelete("{id:guid}/shares/{targetUserId}")]
    public async Task<IActionResult> UnshareVm(Guid id, string targetUserId)
    {
        var res = await _vmService.UnshareVmAsync(UserId, id, targetUserId, IsAdmin);
        if (!res.Success) return BadRequest(new { error = res.Error });
        return Ok(new { message = "Share revoked." });
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> DeleteVm(Guid id)
    {
        var res = await _vmService.DeleteVmAsync(UserId, id, IsAdmin);
        if (!res.Success) return BadRequest(new { error = res.Error });
        return Ok(new { message = "VM deletion queued." });
    }

    [HttpPost("{id:guid}/console-ticket")]
    public async Task<IActionResult> CreateConsoleTicket(Guid id)
    {
        var vm = await _db.VirtualMachines
            .Include(v => v.ProxmoxNode)
            .Include(v => v.Shares)
            .FirstOrDefaultAsync(v => v.Id == id && (IsAdmin || v.UserId == UserId || v.Shares.Any(s => s.SharedWithUserId == UserId && s.Permission != VmSharePermission.Viewer)));

        if (vm == null || vm.ProxmoxVmId == null)
            return NotFound(new { error = "VM not found or not provisioned yet." });

        try
        {
            var ticket = await _proxmox.CreateVncTicketAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value);
            return Ok(ticket);
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }
}
