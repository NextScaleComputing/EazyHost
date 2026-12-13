using System.Net.WebSockets;
using System.Security.Claims;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using EazyHost.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize]
public class VmController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly IVmService _vmService;
    private readonly IWalletService _wallet;
    private readonly IProxmoxService _proxmox;
    private readonly ITenantContext _tenantContext;
    private readonly ILogger<VmController> _logger;

    public VmController(EazyHostDbContext db, IVmService vmService, IWalletService wallet, IProxmoxService proxmox, ITenantContext tenantContext, ILogger<VmController> logger)
    {
        _db = db;
        _vmService = vmService;
        _wallet = wallet;
        _proxmox = proxmox;
        _tenantContext = tenantContext;
        _logger = logger;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    private bool IsAdmin => User.IsInRole(DbSeeder.AdminRole);

    public async Task<IActionResult> Index()
    {
        var activeCluster = await _tenantContext.GetActiveClusterAsync(User);
        if (activeCluster == null)
            return View(new VmListViewModel());

        var ownedVms = await _db.VirtualMachines
            .Include(v => v.VmPlan)
            .Include(v => v.OsTemplate)
            .Include(v => v.AssignedIp)
            .Include(v => v.ProxmoxNode)
            .Include(v => v.Shares)
            .Where(v => v.UserId == UserId && v.Status != VmStatus.Deleted && v.ProxmoxNode.ProxmoxClusterId == activeCluster.Id)
            .OrderByDescending(v => v.CreatedAt)
            .ToListAsync();

        var sharedWithMe = await _db.VirtualMachineShares
            .Include(s => s.VirtualMachine).ThenInclude(v => v.User)
            .Include(s => s.VirtualMachine).ThenInclude(v => v.VmPlan)
            .Include(s => s.VirtualMachine).ThenInclude(v => v.OsTemplate)
            .Include(s => s.VirtualMachine).ThenInclude(v => v.AssignedIp)
            .Include(s => s.VirtualMachine).ThenInclude(v => v.ProxmoxNode)
            .Where(s => s.SharedWithUserId == UserId && s.VirtualMachine.Status != VmStatus.Deleted && s.VirtualMachine.ProxmoxNode.ProxmoxClusterId == activeCluster.Id)
            .OrderByDescending(s => s.SharedAt)
            .ToListAsync();

        return View(new VmListViewModel
        {
            OwnedVms = ownedVms,
            SharedWithMe = sharedWithMe
        });
    }

    [HttpGet]
    public async Task<IActionResult> Deploy(int? planId = null)
    {
        var activeCluster = await _tenantContext.GetActiveClusterAsync(User);
        var clusterId = activeCluster?.Id ?? 0;

        var plans = await _db.VmPlans.Where(p => p.IsActive).OrderBy(p => p.SortOrder).ToListAsync();
        var templates = await _db.OsTemplates
            .Where(t => t.IsActive && t.ProxmoxClusterId == clusterId)
            .OrderBy(t => t.SortOrder)
            .ToListAsync();

        var model = new VmDeployViewModel
        {
            VmPlanId = planId ?? plans.FirstOrDefault(p => p.IsPopular)?.Id ?? plans.FirstOrDefault()?.Id ?? 0,
            OsTemplateId = templates.FirstOrDefault()?.Id ?? 0,
            Hostname = $"vm-{Random.Shared.Next(1000, 9999)}.eazyhost.local",
            UserBalance = await _wallet.GetBalanceAsync(UserId),
            Plans = plans,
            Templates = templates
        };

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deploy(VmDeployViewModel model)
    {
        var activeCluster = await _tenantContext.GetActiveClusterAsync(User);
        var clusterId = activeCluster?.Id ?? 0;

        if (!ModelState.IsValid || activeCluster == null)
        {
            if (activeCluster == null)
                ModelState.AddModelError(string.Empty, "No active Proxmox cluster tenant is assigned to your account.");
            model.Plans = await _db.VmPlans.Where(p => p.IsActive).OrderBy(p => p.SortOrder).ToListAsync();
            model.Templates = await _db.OsTemplates.Where(t => t.IsActive && t.ProxmoxClusterId == clusterId).OrderBy(t => t.SortOrder).ToListAsync();
            model.UserBalance = await _wallet.GetBalanceAsync(UserId);
            return View(model);
        }

        var result = await _vmService.DeployVmAsync(UserId, new VmDeployRequest
        {
            ClusterId = activeCluster.Id,
            VmPlanId = model.VmPlanId,
            OsTemplateId = model.OsTemplateId,
            Hostname = model.Hostname,
            RootPassword = model.RootPassword,
            SshPublicKey = model.SshPublicKey
        });

        if (!result.Success)
        {
            ModelState.AddModelError(string.Empty, result.Error!);
            model.Plans = await _db.VmPlans.Where(p => p.IsActive).OrderBy(p => p.SortOrder).ToListAsync();
            model.Templates = await _db.OsTemplates.Where(t => t.IsActive && t.ProxmoxClusterId == clusterId).OrderBy(t => t.SortOrder).ToListAsync();
            model.UserBalance = await _wallet.GetBalanceAsync(UserId);
            return View(model);
        }

        TempData["Success"] = $"Provisioning started for {result.Data!.Hostname}! Your VM will be ready shortly.";
        return RedirectToAction(nameof(Details), new { id = result.Data.Id });
    }

    public async Task<IActionResult> Details(int id)
    {
        var activeCluster = await _tenantContext.GetActiveClusterAsync(User);
        if (activeCluster == null) return NotFound();

        var vm = await _db.VirtualMachines
            .Include(v => v.User)
            .Include(v => v.VmPlan)
            .Include(v => v.OsTemplate)
            .Include(v => v.AssignedIp)
            .Include(v => v.ProxmoxNode)
            .Include(v => v.Shares).ThenInclude(s => s.SharedWithUser)
            .FirstOrDefaultAsync(v => v.Id == id &&
                v.ProxmoxNode.ProxmoxClusterId == activeCluster.Id &&
                (IsAdmin || v.UserId == UserId || v.Shares.Any(s => s.SharedWithUserId == UserId)));

        if (vm == null) return NotFound();

        var isOwnerOrAdmin = IsAdmin || vm.UserId == UserId;
        var myShare = vm.Shares.FirstOrDefault(s => s.SharedWithUserId == UserId);

        var model = new VmDetailsViewModel
        {
            Vm = vm,
            IsOwnerOrAdmin = isOwnerOrAdmin,
            MySharePermission = myShare?.Permission,
            Shares = vm.Shares.OrderBy(s => s.SharedAt).ToList(),
            Templates = await _db.OsTemplates
                .Where(t => t.IsActive && t.ProxmoxClusterId == activeCluster.Id)
                .OrderBy(t => t.SortOrder)
                .ToListAsync(),
            RecentJobs = await _db.ProvisioningJobs
                .Where(j => j.VirtualMachineId == vm.Id)
                .OrderByDescending(j => j.CreatedAt)
                .Take(10)
                .ToListAsync()
        };

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Rename(int id, string hostname)
    {
        if (string.IsNullOrWhiteSpace(hostname))
        {
            TempData["Error"] = "Hostname cannot be empty.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var activeCluster = await _tenantContext.GetActiveClusterAsync(User);
        if (activeCluster == null) return NotFound();

        var vm = await _db.VirtualMachines
            .Include(v => v.ProxmoxNode)
            .FirstOrDefaultAsync(v => v.Id == id && v.ProxmoxNode.ProxmoxClusterId == activeCluster.Id && (IsAdmin || v.UserId == UserId));
        if (vm == null) return NotFound();

        vm.Hostname = hostname.Trim();
        vm.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        TempData["Success"] = $"Renamed VM to '{vm.Hostname}'.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Share(int id, string email, VmSharePermission permission)
    {
        var res = await _vmService.ShareVmAsync(UserId, id, email, permission, IsAdmin);
        if (res.Success)
            TempData["Success"] = $"Shared VM with {email} ({permission}).";
        else
            TempData["Error"] = res.Error;

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unshare(int id, string targetUserId)
    {
        var res = await _vmService.UnshareVmAsync(UserId, id, targetUserId, IsAdmin);
        if (res.Success)
            TempData["Success"] = "Revoked shared access.";
        else
            TempData["Error"] = res.Error;

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet]
    public async Task<IActionResult> Stats(int id)
    {
        var vm = await _db.VirtualMachines
            .Include(v => v.ProxmoxNode)
            .Include(v => v.AssignedIp)
            .Include(v => v.Shares)
            .FirstOrDefaultAsync(v => v.Id == id && (IsAdmin || v.UserId == UserId || v.Shares.Any(s => s.SharedWithUserId == UserId)));

        if (vm == null) return NotFound();

        var isProvisioned = vm.ProxmoxNode.HypervisorType == HypervisorType.HyperV
            ? !string.IsNullOrWhiteSpace(vm.ExternalVmId)
            : vm.ProxmoxVmId.HasValue;

        if (!isProvisioned || vm.Status is VmStatus.Pending or VmStatus.Provisioning or VmStatus.Rebuilding or VmStatus.Deleting or VmStatus.Deleted)
        {
            return Json(new
            {
                dbStatus = vm.Status.ToString(),
                proxmoxVmId = vm.ProxmoxVmId,
                externalVmId = vm.ExternalVmId,
                ipAddress = vm.AssignedIp?.Address,
                lastError = vm.LastError,
                stats = (object?)null
            });
        }

        var statsResult = await _vmService.GetVmStatsAsync(UserId, id, IsAdmin);
        return Json(new
        {
            dbStatus = vm.Status.ToString(),
            proxmoxVmId = vm.ProxmoxVmId,
            externalVmId = vm.ExternalVmId,
            ipAddress = vm.AssignedIp?.Address,
            lastError = vm.LastError,
            stats = statsResult.Success ? statsResult.Data : null,
            statsError = statsResult.Error
        });
    }

    [HttpGet]
    public async Task<IActionResult> DownloadRdp(int id, string mode = "vmconnect")
    {
        var activeCluster = await _tenantContext.GetActiveClusterAsync(User);
        if (activeCluster == null) return NotFound();

        var vm = await _db.VirtualMachines
            .Include(v => v.ProxmoxNode)
            .Include(v => v.AssignedIp)
            .Include(v => v.Shares)
            .FirstOrDefaultAsync(v => v.Id == id &&
                v.ProxmoxNode.ProxmoxClusterId == activeCluster.Id &&
                (IsAdmin || v.UserId == UserId || v.Shares.Any(s => s.SharedWithUserId == UserId && s.Permission != VmSharePermission.Viewer)));

        if (vm == null) return NotFound();

        string rdp;
        string fileName;
        if (mode.Equals("guest", StringComparison.OrdinalIgnoreCase))
        {
            var ip = vm.AssignedIp?.Address ?? vm.Hostname;
            rdp = $"full address:s:{ip}\r\nusername:s:{vm.RootUsername}\r\nprompt for credentials:i:1\r\nadministrative session:i:1\r\n";
            fileName = $"{vm.Hostname}-rdp.rdp";
        }
        else
        {
            var host = vm.ProxmoxNode.Host.Replace("https://", "", StringComparison.OrdinalIgnoreCase)
                .Replace("http://", "", StringComparison.OrdinalIgnoreCase)
                .Split(':')[0];
            rdp = $"full address:s:{host}\r\nserver port:i:2179\r\nvmconnect:i:1\r\npcb:s:{vm.ExternalVmId}\r\nnegotiate security layer:i:0\r\nauthentication level:i:0\r\n";
            fileName = $"{vm.Hostname}-vmconnect.rdp";
        }

        return File(System.Text.Encoding.UTF8.GetBytes(rdp), "application/x-rdp", fileName);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Power(int id, VmPowerAction action)
    {
        var res = await _vmService.PowerActionAsync(UserId, id, action, IsAdmin);
        if (res.Success)
            TempData["Success"] = $"Sent '{action}' command to VM.";
        else
            TempData["Error"] = res.Error;

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Rebuild(int id, int osTemplateId, string rootPassword, string? sshPublicKey)
    {
        var res = await _vmService.RebuildVmAsync(UserId, id, new VmRebuildRequest
        {
            OsTemplateId = osTemplateId,
            RootPassword = rootPassword,
            SshPublicKey = sshPublicKey
        }, IsAdmin);

        if (res.Success)
            TempData["Success"] = "OS Rebuild queued! Your VM will be freshly re-imaged with the same IP.";
        else
            TempData["Error"] = res.Error;

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var res = await _vmService.DeleteVmAsync(UserId, id, IsAdmin);
        if (res.Success)
            TempData["Success"] = "VM deletion queued. The VM will be destroyed and its IP released.";
        else
            TempData["Error"] = res.Error;

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Console(int id)
    {
        var vm = await _db.VirtualMachines
            .Include(v => v.ProxmoxNode)
            .Include(v => v.AssignedIp)
            .Include(v => v.Shares)
            .FirstOrDefaultAsync(v => v.Id == id && (IsAdmin || v.UserId == UserId || v.Shares.Any(s => s.SharedWithUserId == UserId && s.Permission != VmSharePermission.Viewer)));

        if (vm == null || vm.ProxmoxVmId == null)
        {
            TempData["Error"] = "Console is unavailable or requires Operator/CoAdmin access.";
            return RedirectToAction(nameof(Details), new { id });
        }

        try
        {
            var ticket = await _proxmox.CreateVncTicketAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value);
            ViewBag.VncTicket = ticket.Ticket;
            ViewBag.VncPort = ticket.Port;
            return View(vm);
        }
        catch (Exception ex)
        {
            TempData["Error"] = $"Failed to initialize VNC console: {ex.Message}";
            return RedirectToAction(nameof(Details), new { id });
        }
    }

    [Route("/Vm/VncWebSocket/{id:int}")]
    public async Task VncWebSocket(int id, string ticket, int port)
    {
        if (!HttpContext.WebSockets.IsWebSocketRequest)
        {
            HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var vm = await _db.VirtualMachines
            .Include(v => v.ProxmoxNode)
            .Include(v => v.Shares)
            .FirstOrDefaultAsync(v => v.Id == id && (IsAdmin || v.UserId == UserId || v.Shares.Any(s => s.SharedWithUserId == UserId && s.Permission != VmSharePermission.Viewer)));

        if (vm == null || vm.ProxmoxVmId == null)
        {
            HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        try
        {
            using var proxmoxWs = await _proxmox.ConnectVncWebSocketAsync(
                vm.ProxmoxNode,
                vm.ProxmoxVmId.Value,
                new ProxmoxConsoleTicket { Ticket = ticket, Port = port },
                HttpContext.RequestAborted);

            var requestedProtocol = HttpContext.WebSockets.WebSocketRequestedProtocols.FirstOrDefault();
            using var browserWs = requestedProtocol != null
                ? await HttpContext.WebSockets.AcceptWebSocketAsync(requestedProtocol)
                : await HttpContext.WebSockets.AcceptWebSocketAsync();

            var ct = HttpContext.RequestAborted;
            var t1 = PumpWebSocketAsync(browserWs, proxmoxWs, ct);
            var t2 = PumpWebSocketAsync(proxmoxWs, browserWs, ct);
            await Task.WhenAny(t1, t2);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VNC WebSocket proxy failed for VM {VmId} (PVE VMID {ProxmoxVmId})", vm.Id, vm.ProxmoxVmId);
            if (!HttpContext.Response.HasStarted)
                HttpContext.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
    }

    private static async Task PumpWebSocketAsync(WebSocket source, WebSocket destination, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        try
        {
            while (source.State == WebSocketState.Open && destination.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var result = await source.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await destination.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closed", ct);
                    break;
                }

                await destination.SendAsync(new ArraySegment<byte>(buffer, 0, result.Count), result.MessageType, result.EndOfMessage, ct);
            }
        }
        catch
        {
            // Connection closed by client or Proxmox
        }
    }
}
