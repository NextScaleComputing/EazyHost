using System.Security.Claims;
using EazyHost.Api.Models;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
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
    private readonly IWalletService _wallet;
    private readonly IVmService _vmService;

    public AdminController(EazyHostDbContext db, IProxmoxService proxmox, IIpamService ipam, IWalletService wallet, IVmService vmService)
    {
        _db = db;
        _proxmox = proxmox;
        _ipam = ipam;
        _wallet = wallet;
        _vmService = vmService;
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

    [HttpGet("nodes/{id:int}/test")]
    public async Task<IActionResult> TestNode(int id)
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

    [HttpPost("users/{userId}/topup")]
    public async Task<IActionResult> TopUpUser(string userId, [FromBody] TopUpRequest request)
    {
        var res = await _wallet.CreditAsync(userId, request.Amount, WalletTransactionType.AdminAdjustment, request.Note ?? "Admin API credit top-up");
        if (!res.Success) return BadRequest(new { error = res.Error });
        return Ok(new { balanceAfter = res.Data!.BalanceAfter });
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
