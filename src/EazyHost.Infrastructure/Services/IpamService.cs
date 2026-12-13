using System.Net;
using EazyHost.Core.Entities;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Infrastructure.Services;

public class IpamService : IIpamService
{
    private readonly EazyHostDbContext _db;

    public IpamService(EazyHostDbContext db)
    {
        _db = db;
    }

    public async Task<IpAddress?> AllocateIpAsync(int proxmoxNodeId, int virtualMachineId, CancellationToken ct = default)
    {
        var clusterId = await _db.ProxmoxNodes
            .Where(n => n.Id == proxmoxNodeId)
            .Select(n => n.ProxmoxClusterId)
            .FirstOrDefaultAsync(ct);

        // Priority: 1. Node-specific IP -> 2. Cluster-tagged IP -> 3. Global unified pool IP
        var ip = await _db.IpAddresses
            .Where(x => x.VirtualMachineId == null && !x.IsReserved && x.ProxmoxNodeId == proxmoxNodeId)
            .OrderBy(x => x.Id)
            .FirstOrDefaultAsync(ct);

        if (ip == null && clusterId.HasValue)
        {
            ip = await _db.IpAddresses
                .Where(x => x.VirtualMachineId == null && !x.IsReserved && x.ProxmoxNodeId == null && x.ProxmoxClusterId == clusterId.Value)
                .OrderBy(x => x.Id)
                .FirstOrDefaultAsync(ct);
        }

        ip ??= await _db.IpAddresses
            .Where(x => x.VirtualMachineId == null && !x.IsReserved && x.ProxmoxNodeId == null && x.ProxmoxClusterId == null)
            .OrderBy(x => x.Id)
            .FirstOrDefaultAsync(ct);

        if (ip == null) return null;

        ip.VirtualMachineId = virtualMachineId;
        await _db.SaveChangesAsync(ct);
        return ip;
    }

    public async Task<ServiceResult> AssignIpToVmAsync(int ipAddressId, int virtualMachineId, CancellationToken ct = default)
    {
        var ip = await _db.IpAddresses.FirstOrDefaultAsync(x => x.Id == ipAddressId, ct);
        if (ip == null) return ServiceResult.Fail("IP address not found.");
        if (ip.VirtualMachineId != null && ip.VirtualMachineId != virtualMachineId)
            return ServiceResult.Fail($"IP {ip.Address} is already assigned to another VM.");

        var vm = await _db.VirtualMachines.FirstOrDefaultAsync(v => v.Id == virtualMachineId, ct);
        if (vm == null) return ServiceResult.Fail("Target virtual machine not found.");

        // Release any previous IP bound to this VM
        var previous = await _db.IpAddresses.FirstOrDefaultAsync(x => x.VirtualMachineId == virtualMachineId && x.Id != ipAddressId, ct);
        if (previous != null) previous.VirtualMachineId = null;

        ip.VirtualMachineId = virtualMachineId;
        ip.IsReserved = false;
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task ReleaseIpAsync(int virtualMachineId, CancellationToken ct = default)
    {
        var ip = await _db.IpAddresses.FirstOrDefaultAsync(x => x.VirtualMachineId == virtualMachineId, ct);
        if (ip != null)
        {
            ip.VirtualMachineId = null;
            await _db.SaveChangesAsync(ct);
        }
    }

    public async Task ReleaseIpByIdAsync(int ipAddressId, CancellationToken ct = default)
    {
        var ip = await _db.IpAddresses.FirstOrDefaultAsync(x => x.Id == ipAddressId, ct);
        if (ip != null)
        {
            ip.VirtualMachineId = null;
            await _db.SaveChangesAsync(ct);
        }
    }

    public async Task<int> BulkAddIpRangeAsync(
        int? proxmoxNodeId,
        string startIp,
        string endIp,
        int cidrPrefix,
        string gateway,
        int? proxmoxClusterId = null,
        string? notes = null,
        CancellationToken ct = default)
    {
        if (!IPAddress.TryParse(startIp.Trim(), out var start) || !IPAddress.TryParse(endIp.Trim(), out var end))
            throw new ArgumentException("Invalid IPv4 start or end address.");

        var startBytes = start.GetAddressBytes();
        var endBytes = end.GetAddressBytes();
        if (startBytes.Length != 4 || endBytes.Length != 4)
            throw new ArgumentException("Only IPv4 ranges are supported for bulk import.");

        uint startVal = ((uint)startBytes[0] << 24) | ((uint)startBytes[1] << 16) | ((uint)startBytes[2] << 8) | startBytes[3];
        uint endVal = ((uint)endBytes[0] << 24) | ((uint)endBytes[1] << 16) | ((uint)endBytes[2] << 8) | endBytes[3];

        if (endVal < startVal || (endVal - startVal) > 1024)
            throw new ArgumentException("IP range must be valid and at most 1024 addresses per import.");

        if (proxmoxNodeId.HasValue && !proxmoxClusterId.HasValue)
        {
            proxmoxClusterId = await _db.ProxmoxNodes
                .Where(n => n.Id == proxmoxNodeId.Value)
                .Select(n => n.ProxmoxClusterId)
                .FirstOrDefaultAsync(ct);
        }

        var existing = await _db.IpAddresses.Select(x => x.Address).ToHashSetAsync(ct);
        var added = 0;

        for (uint cur = startVal; cur <= endVal; cur++)
        {
            var addr = new IPAddress(new[]
            {
                (byte)(cur >> 24),
                (byte)(cur >> 16),
                (byte)(cur >> 8),
                (byte)cur
            }).ToString();

            if (existing.Contains(addr)) continue;

            _db.IpAddresses.Add(new IpAddress
            {
                Address = addr,
                CidrPrefix = cidrPrefix,
                Gateway = gateway.Trim(),
                ProxmoxClusterId = proxmoxClusterId,
                ProxmoxNodeId = proxmoxNodeId,
                Notes = notes?.Trim()
            });
            added++;
        }

        await _db.SaveChangesAsync(ct);
        return added;
    }
}
