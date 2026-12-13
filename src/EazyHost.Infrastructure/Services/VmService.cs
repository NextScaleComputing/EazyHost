using System.Text.Json;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Infrastructure.Services;

public class VmService : IVmService
{
    private readonly EazyHostDbContext _db;
    private readonly IWalletService _wallet;
    private readonly IIpamService _ipam;
    private readonly IProxmoxService _proxmox;

    public VmService(EazyHostDbContext db, IWalletService wallet, IIpamService ipam, IProxmoxService proxmox)
    {
        _db = db;
        _wallet = wallet;
        _ipam = ipam;
        _proxmox = proxmox;
    }

    private async Task<(VirtualMachine? Vm, bool IsOwner, VmSharePermission? SharePerm)> ResolveAccessAsync(string userId, int vmId, bool isAdmin, CancellationToken ct)
    {
        var vm = await _db.VirtualMachines
            .Include(v => v.ProxmoxNode)
            .Include(v => v.Shares)
            .FirstOrDefaultAsync(v => v.Id == vmId, ct);

        if (vm == null) return (null, false, null);
        if (isAdmin || vm.UserId == userId) return (vm, true, null);

        var share = vm.Shares.FirstOrDefault(s => s.SharedWithUserId == userId);
        if (share != null) return (vm, false, share.Permission);

        return (null, false, null);
    }

    public async Task<ServiceResult<VirtualMachine>> DeployVmAsync(string userId, VmDeployRequest request, CancellationToken ct = default)
    {
        var plan = await _db.VmPlans.FirstOrDefaultAsync(p => p.Id == request.VmPlanId && p.IsActive, ct);
        if (plan == null) return ServiceResult<VirtualMachine>.Fail("Selected VM plan is not available.");

        var template = await _db.OsTemplates.FirstOrDefaultAsync(t => t.Id == request.OsTemplateId && t.IsActive, ct);
        if (template == null) return ServiceResult<VirtualMachine>.Fail("Selected OS template is not available.");

        var node = await _db.ProxmoxNodes
            .Where(n => n.IsActive)
            .OrderBy(n => n.Id)
            .FirstOrDefaultAsync(ct);
        if (node == null) return ServiceResult<VirtualMachine>.Fail("No active Proxmox node is configured.");

        var hasFreeIp = await _db.IpAddresses.AnyAsync(ip => ip.ProxmoxNodeId == node.Id && ip.VirtualMachineId == null && !ip.IsReserved, ct);
        if (!hasFreeIp) return ServiceResult<VirtualMachine>.Fail("No available IP addresses left in the IP pool.");

        var debit = await _wallet.DebitAsync(userId, plan.MonthlyPrice, WalletTransactionType.VmPurchase, $"Deploy {plan.Name} ({request.Hostname})", ct);
        if (!debit.Success) return ServiceResult<VirtualMachine>.Fail(debit.Error!);

        var vm = new VirtualMachine
        {
            UserId = userId,
            ProxmoxNodeId = node.Id,
            VmPlanId = plan.Id,
            OsTemplateId = template.Id,
            Hostname = request.Hostname.Trim().ToLowerInvariant(),
            Status = VmStatus.Pending,
            RootUsername = template.DefaultUsername,
            SshPublicKey = request.SshPublicKey?.Trim(),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _db.VirtualMachines.Add(vm);
        await _db.SaveChangesAsync(ct);

        var assignedIp = await _ipam.AllocateIpAsync(node.Id, vm.Id, ct);
        if (assignedIp == null)
        {
            await _wallet.CreditAsync(userId, plan.MonthlyPrice, WalletTransactionType.Refund, $"Refund: no IP available for {vm.Hostname}", ct);
            _db.VirtualMachines.Remove(vm);
            await _db.SaveChangesAsync(ct);
            return ServiceResult<VirtualMachine>.Fail("Failed to allocate IP address. Credits refunded.");
        }

        var order = new Order
        {
            OrderNumber = $"EZH-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
            UserId = userId,
            VmPlanId = plan.Id,
            VirtualMachineId = vm.Id,
            Amount = plan.MonthlyPrice,
            Status = OrderStatus.Paid,
            CreatedAt = DateTime.UtcNow
        };
        _db.Orders.Add(order);

        var payload = new ProvisioningPayload
        {
            RootPassword = request.RootPassword,
            SshPublicKey = request.SshPublicKey
        };

        _db.ProvisioningJobs.Add(new ProvisioningJob
        {
            VirtualMachineId = vm.Id,
            JobType = ProvisioningJobType.Provision,
            Status = ProvisioningJobStatus.Queued,
            PayloadJson = JsonSerializer.Serialize(payload),
            CreatedAt = DateTime.UtcNow
        });

        await _db.SaveChangesAsync(ct);
        return ServiceResult<VirtualMachine>.Ok(vm);
    }

    public async Task<ServiceResult> RebuildVmAsync(string userId, int vmId, VmRebuildRequest request, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, isOwner, sharePerm) = await ResolveAccessAsync(userId, vmId, isAdmin, ct);
        if (vm == null) return ServiceResult.Fail("Virtual machine not found.");
        if (!isOwner && sharePerm != VmSharePermission.CoAdmin)
            return ServiceResult.Fail("Only the VM owner or a Co-Admin can rebuild this VM.");

        if (vm.Status is VmStatus.Provisioning or VmStatus.Rebuilding or VmStatus.Deleting)
            return ServiceResult.Fail("VM is currently busy with another operation.");

        var template = await _db.OsTemplates.FirstOrDefaultAsync(t => t.Id == request.OsTemplateId && t.IsActive, ct);
        if (template == null) return ServiceResult.Fail("Selected OS template is not available.");

        vm.Status = VmStatus.Rebuilding;
        vm.OsTemplateId = template.Id;
        vm.RootUsername = template.DefaultUsername;
        vm.SshPublicKey = request.SshPublicKey?.Trim();
        vm.UpdatedAt = DateTime.UtcNow;

        var payload = new ProvisioningPayload
        {
            NewOsTemplateId = template.Id,
            RootPassword = request.RootPassword,
            SshPublicKey = request.SshPublicKey
        };

        _db.ProvisioningJobs.Add(new ProvisioningJob
        {
            VirtualMachineId = vm.Id,
            JobType = ProvisioningJobType.Rebuild,
            Status = ProvisioningJobStatus.Queued,
            PayloadJson = JsonSerializer.Serialize(payload),
            CreatedAt = DateTime.UtcNow
        });

        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> DeleteVmAsync(string userId, int vmId, bool isAdmin = false, CancellationToken ct = default)
    {
        var vm = await _db.VirtualMachines.FirstOrDefaultAsync(v => v.Id == vmId && (isAdmin || v.UserId == userId), ct);
        if (vm == null) return ServiceResult.Fail("Only the VM owner or an administrator can destroy this VM.");

        vm.Status = VmStatus.Deleting;
        vm.UpdatedAt = DateTime.UtcNow;

        _db.ProvisioningJobs.Add(new ProvisioningJob
        {
            VirtualMachineId = vm.Id,
            JobType = ProvisioningJobType.Delete,
            Status = ProvisioningJobStatus.Queued,
            CreatedAt = DateTime.UtcNow
        });

        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> PowerActionAsync(string userId, int vmId, VmPowerAction action, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, isOwner, sharePerm) = await ResolveAccessAsync(userId, vmId, isAdmin, ct);
        if (vm == null || vm.ProxmoxVmId == null)
            return ServiceResult.Fail("Virtual machine not ready or not found.");

        if (!isOwner && sharePerm == VmSharePermission.Viewer)
            return ServiceResult.Fail("Viewers cannot control VM power state. Ask the owner for Operator or CoAdmin access.");

        try
        {
            await _proxmox.PowerActionAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value, action, ct);
            vm.Status = action is VmPowerAction.Start or VmPowerAction.Reboot ? VmStatus.Running : VmStatus.Stopped;
            vm.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Ok();
        }
        catch (Exception ex)
        {
            return ServiceResult.Fail(ex.Message);
        }
    }

    public async Task<ServiceResult<ProxmoxVmStats>> GetVmStatsAsync(string userId, int vmId, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, _, _) = await ResolveAccessAsync(userId, vmId, isAdmin, ct);
        if (vm == null || vm.ProxmoxVmId == null)
            return ServiceResult<ProxmoxVmStats>.Fail("VM not found or not yet provisioned.");

        try
        {
            var stats = await _proxmox.GetVmStatsAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value, ct);
            return ServiceResult<ProxmoxVmStats>.Ok(stats);
        }
        catch (Exception ex)
        {
            return ServiceResult<ProxmoxVmStats>.Fail(ex.Message);
        }
    }

    public async Task<ServiceResult<VirtualMachineShare>> ShareVmAsync(string ownerOrAdminUserId, int vmId, string targetEmail, VmSharePermission permission, bool isAdmin = false, CancellationToken ct = default)
    {
        var vm = await _db.VirtualMachines.FirstOrDefaultAsync(v => v.Id == vmId && (isAdmin || v.UserId == ownerOrAdminUserId), ct);
        if (vm == null) return ServiceResult<VirtualMachineShare>.Fail("Only the VM owner or an administrator can share this VM.");

        var normalized = targetEmail.Trim().ToUpperInvariant();
        var targetUser = await _db.Users.FirstOrDefaultAsync(u => u.NormalizedEmail == normalized, ct);
        if (targetUser == null) return ServiceResult<VirtualMachineShare>.Fail($"No user found with email '{targetEmail}'.");

        if (targetUser.Id == vm.UserId)
            return ServiceResult<VirtualMachineShare>.Fail("That user is already the primary owner of this VM.");

        var existing = await _db.VirtualMachineShares
            .FirstOrDefaultAsync(s => s.VirtualMachineId == vmId && s.SharedWithUserId == targetUser.Id, ct);

        if (existing != null)
        {
            existing.Permission = permission;
            await _db.SaveChangesAsync(ct);
            return ServiceResult<VirtualMachineShare>.Ok(existing);
        }

        var share = new VirtualMachineShare
        {
            VirtualMachineId = vmId,
            SharedWithUserId = targetUser.Id,
            Permission = permission,
            SharedAt = DateTime.UtcNow
        };
        _db.VirtualMachineShares.Add(share);
        await _db.SaveChangesAsync(ct);
        return ServiceResult<VirtualMachineShare>.Ok(share);
    }

    public async Task<ServiceResult> UnshareVmAsync(string ownerOrAdminUserId, int vmId, string targetUserId, bool isAdmin = false, CancellationToken ct = default)
    {
        var vm = await _db.VirtualMachines.FirstOrDefaultAsync(v => v.Id == vmId && (isAdmin || v.UserId == ownerOrAdminUserId), ct);
        if (vm == null) return ServiceResult.Fail("Only the VM owner or an administrator can manage shares.");

        var share = await _db.VirtualMachineShares
            .FirstOrDefaultAsync(s => s.VirtualMachineId == vmId && s.SharedWithUserId == targetUserId, ct);
        if (share == null) return ServiceResult.Fail("Share not found.");

        _db.VirtualMachineShares.Remove(share);
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult<int>> ImportExistingVmsFromProxmoxAsync(string adminUserId, CancellationToken ct = default)
    {
        var nodes = await _db.ProxmoxNodes.Where(n => n.IsActive).OrderBy(n => n.Id).ToListAsync(ct);
        if (!nodes.Any()) return ServiceResult<int>.Fail("No active Proxmox nodes configured.");

        var primaryNode = nodes.First();
        var clusterVms = await _proxmox.ListClusterVmsAsync(primaryNode, ct);

        var defaultTemplate = await _db.OsTemplates.OrderBy(t => t.SortOrder).FirstOrDefaultAsync(ct);
        if (defaultTemplate == null) return ServiceResult<int>.Fail("No OS template exists in database.");

        var plans = await _db.VmPlans.OrderBy(p => p.CpuCores).ThenBy(p => p.MemoryMb).ToListAsync(ct);
        var defaultPlan = plans.FirstOrDefault();
        if (defaultPlan == null) return ServiceResult<int>.Fail("No VM plan exists in database.");

        var existingVmIds = await _db.VirtualMachines
            .Where(v => v.ProxmoxVmId != null && v.Status != VmStatus.Deleted)
            .Select(v => v.ProxmoxVmId!.Value)
            .ToHashSetAsync(ct);

        var nodesByName = nodes.ToDictionary(n => n.NodeName, StringComparer.OrdinalIgnoreCase);
        var imported = 0;

        foreach (var pveVm in clusterVms.Where(x => !x.IsTemplate && x.Type.Equals("qemu", StringComparison.OrdinalIgnoreCase)))
        {
            if (existingVmIds.Contains(pveVm.VmId)) continue;
            if (!nodesByName.TryGetValue(pveVm.NodeName, out var targetNode)) continue;

            var memMb = (int)Math.Max(512, pveVm.MaxMemBytes / (1024 * 1024));
            var matchedPlan = plans.FirstOrDefault(p => p.CpuCores >= pveVm.MaxCpu && p.MemoryMb >= memMb)
                ?? plans.Last();

            var status = pveVm.Status.Equals("running", StringComparison.OrdinalIgnoreCase)
                ? VmStatus.Running
                : VmStatus.Stopped;

            _db.VirtualMachines.Add(new VirtualMachine
            {
                UserId = adminUserId,
                ProxmoxNodeId = targetNode.Id,
                VmPlanId = matchedPlan.Id,
                OsTemplateId = defaultTemplate.Id,
                ProxmoxVmId = pveVm.VmId,
                Hostname = pveVm.Name,
                Status = status,
                RootUsername = "root",
                IsImported = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });

            existingVmIds.Add(pveVm.VmId);
            imported++;
        }

        await _db.SaveChangesAsync(ct);
        return ServiceResult<int>.Ok(imported);
    }
}
