using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using EazyHost.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Web.Controllers;

[Authorize(Roles = DbSeeder.AdminRole)]
public class IpamController : Controller
{
    private readonly EazyHostDbContext _db;
    private readonly IIpamService _ipam;

    public IpamController(EazyHostDbContext db, IIpamService ipam)
    {
        _db = db;
        _ipam = ipam;
    }

    [HttpGet("/IpPool")]
    [HttpGet("/Admin/IpPool")]
    public async Task<IActionResult> IpPool(Guid? clusterId = null, Guid? nodeId = null)
    {
        if (nodeId.HasValue)
            return Redirect($"/IpPool/All?nodeId={nodeId.Value}");

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem> { new("IP Pool (IPAM)") };

        var groupQuery = _db.IpGroups
            .Include(g => g.ProxmoxCluster)
            .Include(g => g.IpAddresses)
            .AsQueryable();

        if (clusterId.HasValue)
            groupQuery = groupQuery.Where(g => g.ProxmoxClusterId == clusterId.Value || g.ProxmoxClusterId == null);

        var groups = await groupQuery.OrderBy(g => g.NetworkCidr).ThenBy(g => g.Name).ToListAsync();
        var allIpStats = await _db.IpAddresses
            .Select(ip => new { Assigned = ip.VirtualMachineId != null, ip.IsReserved, Ungrouped = ip.IpGroupId == null })
            .ToListAsync();

        var model = new AdminIpGroupsViewModel
        {
            Groups = groups,
            Clusters = await _db.ProxmoxClusters.OrderBy(c => c.Id).ToListAsync(),
            SelectedClusterId = clusterId,
            TotalIps = allIpStats.Count,
            AssignedIps = allIpStats.Count(x => x.Assigned),
            ReservedIps = allIpStats.Count(x => !x.Assigned && x.IsReserved),
            FreeIps = allIpStats.Count(x => !x.Assigned && !x.IsReserved),
            UngroupedCount = allIpStats.Count(x => x.Ungrouped)
        };
        return View("~/Views/Admin/IpPool.cshtml", model);
    }

    [HttpGet("/IpPool/{id:guid}")]
    public async Task<IActionResult> IpGroupDetails(Guid id)
    {
        var group = await _db.IpGroups
            .Include(g => g.ProxmoxCluster)
            .FirstOrDefaultAsync(g => g.Id == id);
        if (group == null) return NotFound();

        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("IP Pool (IPAM)", "/IpPool"),
            new($"{group.Name} ({group.NetworkCidr})")
        };

        var ips = await _db.IpAddresses
            .Include(ip => ip.IpGroup)
            .Include(ip => ip.ProxmoxCluster)
            .Include(ip => ip.ProxmoxNode)
            .Include(ip => ip.VirtualMachine).ThenInclude(v => v!.ProxmoxNode)
            .Where(ip => ip.IpGroupId == id)
            .OrderBy(ip => ip.Address)
            .ToListAsync();

        return View("~/Views/Admin/IpGroupDetails.cshtml", new AdminIpGroupDetailsViewModel
        {
            Group = group,
            IpAddresses = ips,
            Clusters = await _db.ProxmoxClusters.OrderBy(c => c.Id).ToListAsync(),
            AssignableVms = await LoadAssignableVmsAsync()
        });
    }

    [HttpGet("/IpPool/All")]
    public async Task<IActionResult> IpPoolAll(Guid? clusterId = null, Guid? nodeId = null)
    {
        ViewData["Breadcrumbs"] = new List<BreadcrumbItem>
        {
            new("IP Pool (IPAM)", "/IpPool"),
            new("All IP Addresses")
        };

        var query = _db.IpAddresses
            .Include(ip => ip.IpGroup)
            .Include(ip => ip.ProxmoxCluster)
            .Include(ip => ip.ProxmoxNode)
            .Include(ip => ip.VirtualMachine).ThenInclude(v => v!.ProxmoxNode)
            .AsQueryable();

        if (clusterId.HasValue)
            query = query.Where(ip => ip.ProxmoxClusterId == clusterId.Value || (ip.ProxmoxNode != null && ip.ProxmoxNode.ProxmoxClusterId == clusterId.Value));
        if (nodeId.HasValue)
            query = query.Where(ip => ip.ProxmoxNodeId == nodeId.Value);

        return View("~/Views/Admin/IpGroupDetails.cshtml", new AdminIpGroupDetailsViewModel
        {
            Group = null,
            IpAddresses = await query.OrderBy(ip => ip.Address).ToListAsync(),
            Clusters = await _db.ProxmoxClusters.OrderBy(c => c.Id).ToListAsync(),
            SelectedClusterId = clusterId,
            SelectedNodeId = nodeId,
            AssignableVms = await LoadAssignableVmsAsync()
        });
    }

    [HttpPost("/IpPool/Groups/Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateIpGroup(string name, string networkCidr, string gateway, int? vlanId, string? dnsServers, Guid? proxmoxClusterId, string? description)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(networkCidr) || string.IsNullOrWhiteSpace(gateway))
        {
            TempData["Error"] = "Group Name, Network CIDR, and Gateway are required.";
            return RedirectToAction(nameof(IpPool));
        }

        var cidrText = networkCidr.Trim();
        var prefix = ParseCidrPrefix(cidrText, 24);
        var group = new IpGroup
        {
            Name = name.Trim(),
            NetworkCidr = cidrText.Contains('/') ? cidrText : $"{cidrText}/{prefix}",
            CidrPrefix = prefix,
            Gateway = gateway.Trim(),
            VlanId = vlanId,
            DnsServers = dnsServers?.Trim(),
            ProxmoxClusterId = proxmoxClusterId,
            Description = description?.Trim(),
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        _db.IpGroups.Add(group);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Created IP group '{group.Name}' ({group.NetworkCidr}).";
        return RedirectToAction(nameof(IpGroupDetails), new { id = group.Id });
    }

    [HttpPost("/IpPool/Groups/Edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditIpGroup(Guid id, string name, string networkCidr, string gateway, int? vlanId, string? dnsServers, Guid? proxmoxClusterId, string? description, string? returnUrl = null)
    {
        var group = await _db.IpGroups.Include(g => g.IpAddresses).FirstOrDefaultAsync(g => g.Id == id);
        if (group == null) return RedirectToAction(nameof(IpPool));

        var cidrText = string.IsNullOrWhiteSpace(networkCidr) ? group.NetworkCidr : networkCidr.Trim();
        var prefix = ParseCidrPrefix(cidrText, group.CidrPrefix);

        if (!string.IsNullOrWhiteSpace(name)) group.Name = name.Trim();
        group.NetworkCidr = cidrText.Contains('/') ? cidrText : $"{cidrText}/{prefix}";
        group.CidrPrefix = prefix;
        if (!string.IsNullOrWhiteSpace(gateway)) group.Gateway = gateway.Trim();
        group.VlanId = vlanId;
        group.DnsServers = dnsServers?.Trim();
        group.ProxmoxClusterId = proxmoxClusterId;
        group.Description = description?.Trim();

        foreach (var ip in group.IpAddresses)
        {
            ip.CidrPrefix = group.CidrPrefix;
            ip.Gateway = group.Gateway;
            ip.ProxmoxClusterId = group.ProxmoxClusterId;
        }

        await _db.SaveChangesAsync();
        TempData["Success"] = $"Updated IP group '{group.Name}'.";
        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(IpPool));
    }

    [HttpPost("/IpPool/Groups/Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteIpGroup(Guid id)
    {
        var group = await _db.IpGroups.Include(g => g.IpAddresses).FirstOrDefaultAsync(g => g.Id == id);
        if (group == null) return RedirectToAction(nameof(IpPool));

        if (group.IpAddresses.Any(ip => ip.VirtualMachineId != null))
        {
            TempData["Error"] = $"Cannot delete '{group.Name}' while IPs inside it are assigned to VMs.";
            return RedirectToAction(nameof(IpPool));
        }

        _db.IpAddresses.RemoveRange(group.IpAddresses);
        _db.IpGroups.Remove(group);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Deleted IP group '{group.Name}'.";
        return RedirectToAction(nameof(IpPool));
    }

    [HttpPost("/IpPool/BulkImport")]
    [HttpPost("/Admin/BulkAddIps")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BulkAddIps(Guid? ipGroupId, Guid? proxmoxClusterId, Guid? proxmoxNodeId, string startIp, string endIp, int cidrPrefix, string gateway, string? notes, string? returnUrl = null)
    {
        try
        {
            var added = await _ipam.BulkAddIpRangeAsync(proxmoxNodeId, startIp, endIp, cidrPrefix, gateway, proxmoxClusterId, notes, ipGroupId);
            TempData["Success"] = $"Imported {added} new IPv4 address(es) into pool.";
        }
        catch (Exception ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectIpReturn(returnUrl, ipGroupId);
    }

    [HttpPost("/IpPool/AddSingle")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddSingleIp(Guid ipGroupId, string address, bool isReserved, string? notes, string? returnUrl = null)
    {
        var res = await _ipam.AddSingleIpAsync(ipGroupId, address, isReserved, notes);
        if (res.Success)
            TempData["Success"] = $"Added {res.Data!.Address} to group.";
        else
            TempData["Error"] = res.Error;

        return RedirectIpReturn(returnUrl, ipGroupId);
    }

    [HttpPost("/IpPool/ToggleReserve")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleReserveIp(Guid id, string? returnUrl = null)
    {
        var res = await _ipam.ToggleReserveAsync(id);
        if (res.Success)
            TempData["Success"] = "Updated IP reservation status.";
        else
            TempData["Error"] = res.Error;

        return RedirectIpReturn(returnUrl, null);
    }

    [HttpPost("/IpPool/Assign")]
    [HttpPost("/Admin/AssignIp")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignIp(Guid ipAddressId, Guid virtualMachineId, string? returnUrl = null)
    {
        var res = await _ipam.AssignIpToVmAsync(ipAddressId, virtualMachineId);
        if (res.Success)
            TempData["Success"] = "Assigned IP address to virtual machine.";
        else
            TempData["Error"] = res.Error;

        return RedirectIpReturn(returnUrl, null);
    }

    [HttpPost("/IpPool/Release")]
    [HttpPost("/Admin/ReleaseIp")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReleaseIp(Guid id, string? returnUrl = null)
    {
        await _ipam.ReleaseIpByIdAsync(id);
        TempData["Success"] = "Released IP address back to Available pool.";
        return RedirectIpReturn(returnUrl, null);
    }

    [HttpPost("/IpPool/Delete")]
    [HttpPost("/Admin/DeleteIp")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteIp(Guid id, string? returnUrl = null)
    {
        var ip = await _db.IpAddresses.FindAsync(id);
        if (ip == null) return RedirectIpReturn(returnUrl, null);

        if (ip.VirtualMachineId != null)
        {
            TempData["Error"] = $"Cannot delete {ip.Address} because it is currently assigned to a VM.";
            return RedirectIpReturn(returnUrl, ip.IpGroupId);
        }

        var groupId = ip.IpGroupId;
        _db.IpAddresses.Remove(ip);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Removed {ip.Address} from IPAM pool.";
        return RedirectIpReturn(returnUrl, groupId);
    }

    private Task<List<VirtualMachine>> LoadAssignableVmsAsync() =>
        _db.VirtualMachines
            .Include(v => v.ProxmoxNode).ThenInclude(n => n.ProxmoxCluster)
            .Include(v => v.AssignedIp)
            .Where(v => v.Status != VmStatus.Deleted)
            .OrderBy(v => v.Hostname)
            .ToListAsync();

    private IActionResult RedirectIpReturn(string? returnUrl, Guid? groupId)
    {
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl);
        return groupId.HasValue ? RedirectToAction(nameof(IpGroupDetails), new { id = groupId.Value }) : RedirectToAction(nameof(IpPool));
    }

    private static int ParseCidrPrefix(string cidr, int fallback)
    {
        var parts = cidr.Split('/');
        if (parts.Length == 2 && int.TryParse(parts[1], out var p) && p is >= 8 and <= 32)
            return p;
        return fallback;
    }
}
