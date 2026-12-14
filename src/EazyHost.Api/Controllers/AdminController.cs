using System.Security.Claims;
using EazyHost.Api.Models;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Api.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
[ApiController]
[Route("api/[controller]")]
public class AdminController : ControllerBase
{
    private readonly EazyHostDbContext _db;
    private readonly IProxmoxService _proxmox;
    private readonly IIpamService _ipam;
    private readonly IVmService _vmService;
    private readonly UserManager<ApplicationUser> _userManager;

    public AdminController(
        EazyHostDbContext db,
        IProxmoxService proxmox,
        IIpamService ipam,
        IVmService vmService,
        UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _proxmox = proxmox;
        _ipam = ipam;
        _vmService = vmService;
        _userManager = userManager;
    }

    [HttpGet("overview")]
    public async Task<IActionResult> Overview()
    {
        return Ok(new
        {
            totalUsers = await _db.Users.CountAsync(),
            activeVms = await _db.VirtualMachines.CountAsync(v => v.Status != VmStatus.Deleted),
            activeNodes = await _db.ProxmoxNodes.CountAsync(n => n.IsActive),
            totalIps = await _db.IpAddresses.CountAsync(),
            freeIps = await _db.IpAddresses.CountAsync(ip => ip.VirtualMachineId == null && !ip.IsReserved),
            activeJobs = await _db.ProvisioningJobs.CountAsync(j => j.Status == ProvisioningJobStatus.Queued || j.Status == ProvisioningJobStatus.Running)
        });
    }

    [HttpGet("nodes")]
    public async Task<IActionResult> Nodes()
    {
        var nodes = await _db.ProxmoxNodes
            .OrderBy(n => n.Id)
            .Select(n => new
            {
                n.Id,
                n.Name,
                n.Host,
                n.Port,
                n.NodeName,
                n.StoragePool,
                n.BridgeName,
                n.IsActive,
                VmCount = n.VirtualMachines.Count(v => v.Status != VmStatus.Deleted),
                FreeIps = n.IpAddresses.Count(ip => ip.VirtualMachineId == null && !ip.IsReserved)
            })
            .ToListAsync();

        return Ok(nodes);
    }

    [HttpGet("nodes/{id:guid}")]
    public async Task<IActionResult> NodeDetails(Guid id)
    {
        var node = await _db.ProxmoxNodes.FindAsync(id);
        if (node == null) return NotFound();

        var liveStatus = await _proxmox.TestConnectionAsync(node);
        var vms = await _db.VirtualMachines
            .Where(v => v.ProxmoxNodeId == id && v.Status != VmStatus.Deleted)
            .OrderBy(v => v.ProxmoxVmId)
            .Select(v => new
            {
                v.Id,
                v.ProxmoxVmId,
                v.Hostname,
                Status = v.Status.ToString(),
                Owner = v.User.FullName,
                IpAddress = v.AssignedIp != null ? v.AssignedIp.Address : null
            })
            .ToListAsync();

        return Ok(new
        {
            node = new { node.Id, node.Name, node.Host, node.Port, node.NodeName, node.StoragePool, node.BridgeName, node.IsActive },
            liveStatus,
            vms
        });
    }

    [HttpGet("nodes/{id:guid}/test")]
    public async Task<IActionResult> TestNode(Guid id)
    {
        var node = await _db.ProxmoxNodes.FindAsync(id);
        if (node == null) return NotFound();

        var status = await _proxmox.TestConnectionAsync(node);
        return Ok(status);
    }

    [HttpPost("ip-pool/bulk")]
    public async Task<IActionResult> BulkAddIps([FromBody] BulkIpImportRequest request)
    {
        try
        {
            var added = await _ipam.BulkAddIpRangeAsync(request.ProxmoxNodeId, request.StartIp, request.EndIp, request.CidrPrefix, request.Gateway);
            return Ok(new { added });
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("users")]
    public async Task<IActionResult> CreateUser([FromBody] CreateEnterpriseUserRequest request)
    {
        var user = new ApplicationUser
        {
            UserName = request.Email.Trim(),
            Email = request.Email.Trim(),
            FullName = request.FullName.Trim(),
            EmailConfirmed = true
        };

        var res = await _userManager.CreateAsync(user, request.Password);
        if (!res.Succeeded)
            return BadRequest(new { errors = res.Errors.Select(e => e.Description) });

        var role = request.Role == DbSeeder.AdminRole ? DbSeeder.AdminRole : DbSeeder.CustomerRole;
        await _userManager.AddToRoleAsync(user, role);
        return Ok(new { user.Id, user.Email, user.FullName, role });
    }

    [HttpPost("import-proxmox-vms")]
    public async Task<IActionResult> ImportProxmoxVms()
    {
        var adminId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var res = await _vmService.ImportExistingVmsFromProxmoxAsync(adminId);
        if (!res.Success) return BadRequest(new { error = res.Error });
        return Ok(new { imported = res.Data });
    }
}
