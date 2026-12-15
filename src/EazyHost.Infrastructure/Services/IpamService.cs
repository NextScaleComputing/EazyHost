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

    public async Task<IpAddress?> AllocateIpAsync(Guid proxmoxNodeId, Guid virtualMachineId, Guid? ipGroupId = null, Guid? ipAddressId = null, CancellationToken ct = default)
    {
        IpAddress? ip = null;

        if (ipAddressId.HasValue)
        {
            ip = await _db.IpAddresses
                .FirstOrDefaultAsync(x =>
                    x.Id == ipAddressId.Value &&
                    x.VirtualMachineId == null &&
                    !x.IsReserved &&
                    (!ipGroupId.HasValue || x.IpGroupId == ipGroupId.Value), ct);
        }
        else if (ipGroupId.HasValue)
        {
            ip = await _db.IpAddresses
                .Where(x => x.VirtualMachineId == null && !x.IsReserved && x.IpGroupId == ipGroupId.Value)
                .OrderBy(x => x.Id)
                .FirstOrDefaultAsync(ct);
        }
        else
        {
            var clusterId = await _db.ProxmoxNodes
                .Where(n => n.Id == proxmoxNodeId)
                .Select(n => n.ProxmoxClusterId)
                .FirstOrDefaultAsync(ct);

            ip = await _db.IpAddresses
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
        }

        if (ip == null) return null;

        ip.VirtualMachineId = virtualMachineId;
        await _db.SaveChangesAsync(ct);
        return ip;
    }

    public async Task<ServiceResult> AssignIpToVmAsync(Guid ipAddressId, Guid virtualMachineId, CancellationToken ct = default)
    {
        var ip = await _db.IpAddresses.FirstOrDefaultAsync(x => x.Id == ipAddressId, ct);
        if (ip == null) return ServiceResult.Fail("IP address not found.");
        if (ip.VirtualMachineId != null && ip.VirtualMachineId != virtualMachineId)
            return ServiceResult.Fail($"IP {ip.Address} is already assigned to another VM.");

        var vm = await _db.VirtualMachines.FirstOrDefaultAsync(v => v.Id == virtualMachineId, ct);
        if (vm == null) return ServiceResult.Fail("Target virtual machine not found.");

        var previous = await _db.IpAddresses.FirstOrDefaultAsync(x => x.VirtualMachineId == virtualMachineId && x.Id != ipAddressId, ct);
        if (previous != null) previous.VirtualMachineId = null;

        ip.VirtualMachineId = virtualMachineId;
        ip.IsReserved = false;
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task ReleaseIpAsync(Guid virtualMachineId, CancellationToken ct = default)
    {
        var ip = await _db.IpAddresses.FirstOrDefaultAsync(x => x.VirtualMachineId == virtualMachineId, ct);
        if (ip != null)
        {
            ip.VirtualMachineId = null;
            await _db.SaveChangesAsync(ct);
        }
    }

    public async Task ReleaseIpByIdAsync(Guid ipAddressId, CancellationToken ct = default)
    {
        var ip = await _db.IpAddresses.FirstOrDefaultAsync(x => x.Id == ipAddressId, ct);
        if (ip != null)
        {
            ip.VirtualMachineId = null;
            await _db.SaveChangesAsync(ct);
        }
    }

    public async Task<ServiceResult> ToggleReserveAsync(Guid ipAddressId, CancellationToken ct = default)
    {
        var ip = await _db.IpAddresses.FirstOrDefaultAsync(x => x.Id == ipAddressId, ct);
        if (ip == null) return ServiceResult.Fail("IP address not found.");
        if (ip.VirtualMachineId != null) return ServiceResult.Fail("Cannot reserve an IP that is currently assigned to a VM.");

        ip.IsReserved = !ip.IsReserved;
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult<IpAddress>> AddSingleIpAsync(Guid ipGroupId, string address, bool isReserved = false, string? notes = null, CancellationToken ct = default)
    {
        var group = await _db.IpGroups.FindAsync(new object[] { ipGroupId }, ct);
        if (group == null) return ServiceResult<IpAddress>.Fail("IP group not found.");

        if (!IPAddress.TryParse(address.Trim(), out var parsed))
            return ServiceResult<IpAddress>.Fail("Invalid IPv4 address.");

        var normalized = parsed.ToString();
        if (await _db.IpAddresses.AnyAsync(x => x.Address == normalized, ct))
            return ServiceResult<IpAddress>.Fail($"IP {normalized} already exists in IPAM.");

        var entity = new IpAddress
        {
            Address = normalized,
            CidrPrefix = group.CidrPrefix,
            Gateway = group.Gateway,
            IpGroupId = group.Id,
            ProxmoxClusterId = group.ProxmoxClusterId,
            IsReserved = isReserved,
            Notes = notes?.Trim()
        };
        _db.IpAddresses.Add(entity);
        await _db.SaveChangesAsync(ct);
        return ServiceResult<IpAddress>.Ok(entity);
    }

    public async Task<int> BulkAddIpRangeAsync(
        Guid? proxmoxNodeId,
        string startIp,
        string endIp,
        int cidrPrefix,
        string gateway,
        Guid? proxmoxClusterId = null,
        string? notes = null,
        Guid? ipGroupId = null,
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

        if (ipGroupId.HasValue)
        {
            var group = await _db.IpGroups.FindAsync(new object[] { ipGroupId.Value }, ct);
            if (group != null)
            {
                cidrPrefix = group.CidrPrefix;
                gateway = group.Gateway;
                proxmoxClusterId ??= group.ProxmoxClusterId;
            }
        }
        else if (proxmoxNodeId.HasValue && !proxmoxClusterId.HasValue)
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
                IpGroupId = ipGroupId,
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
