using System.Text.Json;
using System.Text.RegularExpressions;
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
    private readonly IHyperVService _hyperV;
    private readonly ISecretProtector _protector;

    public VmService(EazyHostDbContext db, IWalletService wallet, IIpamService ipam, IProxmoxService proxmox, IHyperVService hyperV, ISecretProtector protector)
    {
        _db = db;
        _wallet = wallet;
        _ipam = ipam;
        _proxmox = proxmox;
        _hyperV = hyperV;
        _protector = protector;
    }

    private string? ProtectInitialPassword(string? password) =>
        string.IsNullOrWhiteSpace(password) ? null : _protector.Protect(password);

    private async Task<(VirtualMachine? Vm, bool IsOwner, VmSharePermission? SharePerm)> ResolveAccessAsync(string userId, Guid vmId, bool isAdmin, CancellationToken ct)
    {
        var vm = await _db.VirtualMachines
            .Include(v => v.ProxmoxNode)
            .Include(v => v.Shares)
            .Include(v => v.Project).ThenInclude(p => p!.Members)
            .FirstOrDefaultAsync(v => v.Id == vmId, ct);

        if (vm == null) return (null, false, null);
        if (isAdmin || vm.UserId == userId) return (vm, true, null);

        var projectMember = vm.Project?.Members.FirstOrDefault(m => m.UserId == userId);
        if (projectMember != null && projectMember.Role is ProjectRole.Owner or ProjectRole.Admin)
            return (vm, true, null);

        VmSharePermission? effective = vm.Shares.FirstOrDefault(s => s.SharedWithUserId == userId)?.Permission;
        if (projectMember != null)
        {
            var projPerm = projectMember.Role == ProjectRole.Operator ? VmSharePermission.Operator : VmSharePermission.Viewer;
            effective = effective.HasValue ? (VmSharePermission)Math.Max((int)effective.Value, (int)projPerm) : projPerm;
        }

        return effective.HasValue ? (vm, false, effective) : (null, false, null);
    }

    private static readonly Regex UsernameRegex = new(@"^[a-zA-Z_][a-zA-Z0-9._-]{0,31}$", RegexOptions.Compiled);

    private static (string? Username, string? Error) ResolveUsername(string? requested, string templateDefault)
    {
        var candidate = string.IsNullOrWhiteSpace(requested)
            ? (string.IsNullOrWhiteSpace(templateDefault) ? "root" : templateDefault.Trim())
            : requested.Trim();

        if (!UsernameRegex.IsMatch(candidate))
            return (null, "Username must be 1–32 characters, start with a letter or underscore, and contain only letters, numbers, dots, hyphens, or underscores.");

        return (candidate, null);
    }

    private static string? ValidateTemplateRequirements(OsTemplate template, VmPlan? plan, string? rootPassword)
    {
        if (plan != null)
        {
            if (template.MinCpuCores > 0 && plan.CpuCores < template.MinCpuCores)
                return $"Template '{template.Name}' requires at least {template.MinCpuCores} vCPU core(s), but plan '{plan.Name}' only provides {plan.CpuCores}.";

            if (template.MinMemoryMb > 0 && plan.MemoryMb < template.MinMemoryMb)
                return $"Template '{template.Name}' requires at least {template.MinMemoryMb} MB RAM, but plan '{plan.Name}' only provides {plan.MemoryMb} MB.";

            if (template.MinDiskGb > 0 && plan.DiskGb < template.MinDiskGb)
                return $"Template '{template.Name}' requires at least {template.MinDiskGb} GB disk, but plan '{plan.Name}' only provides {plan.DiskGb} GB.";
        }

        if (template.OsFamily == OsFamily.Windows && string.IsNullOrWhiteSpace(rootPassword))
            return $"Template '{template.Name}' is a Windows OS template and requires an Administrator password.";

        return null;
    }

    public async Task<ServiceResult<VirtualMachine>> DeployVmAsync(string userId, VmDeployRequest request, CancellationToken ct = default)
    {
        if (request.ClusterId.HasValue)
        {
            var cluster = await _db.ProxmoxClusters.FirstOrDefaultAsync(c => c.Id == request.ClusterId.Value && c.IsActive, ct);
            if (cluster == null) return ServiceResult<VirtualMachine>.Fail("Selected cluster is not available.");
            if (cluster.HypervisorType == HypervisorType.HyperV)
                return ServiceResult<VirtualMachine>.Fail("Deploying new VMs to Hyper-V clusters is disabled. Please select a Proxmox VE cluster.");
        }

        var plan = await _db.VmPlans.FirstOrDefaultAsync(p => p.Id == request.VmPlanId && p.IsActive, ct);
        if (plan == null) return ServiceResult<VirtualMachine>.Fail("Selected VM plan is not available.");

        var template = await _db.OsTemplates.FirstOrDefaultAsync(t =>
            t.Id == request.OsTemplateId &&
            t.IsActive &&
            (!request.ClusterId.HasValue || t.ProxmoxClusterId == request.ClusterId.Value), ct);
        if (template == null) return ServiceResult<VirtualMachine>.Fail("Selected OS template is not available in this cluster.");

        var templateValidationError = ValidateTemplateRequirements(template, plan, request.RootPassword);
        if (templateValidationError != null)
            return ServiceResult<VirtualMachine>.Fail(templateValidationError);

        var nodeQuery = _db.ProxmoxNodes
            .Where(n => n.IsActive && n.HypervisorType == HypervisorType.Proxmox && (!request.ClusterId.HasValue || n.ProxmoxClusterId == request.ClusterId.Value));

        ProxmoxNode? node;
        if (request.ProxmoxNodeId.HasValue)
        {
            var requestedNode = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == request.ProxmoxNodeId.Value && n.IsActive, ct);
            if (requestedNode != null && requestedNode.HypervisorType == HypervisorType.HyperV)
                return ServiceResult<VirtualMachine>.Fail("Deploying new VMs to Hyper-V hosts is disabled. Please select a Proxmox VE host.");

            node = await nodeQuery.FirstOrDefaultAsync(n => n.Id == request.ProxmoxNodeId.Value, ct);
            if (node == null) return ServiceResult<VirtualMachine>.Fail("Selected target node is not active or does not belong to the chosen cluster.");
        }
        else
        {
            node = await nodeQuery
                .OrderBy(n => n.VirtualMachines.Count(v => v.Status != VmStatus.Deleted))
                .ThenBy(n => n.Id)
                .FirstOrDefaultAsync(ct);
            if (node == null) return ServiceResult<VirtualMachine>.Fail("No active Proxmox VE host/node is configured in this cluster.");
        }

        if (request.IpAddressId.HasValue)
        {
            var ipValid = await _db.IpAddresses.AnyAsync(ip =>
                ip.Id == request.IpAddressId.Value &&
                ip.VirtualMachineId == null &&
                !ip.IsReserved &&
                (!request.IpGroupId.HasValue || ip.IpGroupId == request.IpGroupId.Value), ct);
            if (!ipValid)
                return ServiceResult<VirtualMachine>.Fail("Selected IP address is no longer available or does not belong to the chosen IP group.");
        }
        else
        {
            var hasFreeIp = request.IpGroupId.HasValue
                ? await _db.IpAddresses.AnyAsync(ip =>
                    ip.VirtualMachineId == null && !ip.IsReserved && ip.IpGroupId == request.IpGroupId.Value, ct)
                : await _db.IpAddresses.AnyAsync(ip =>
                    ip.VirtualMachineId == null && !ip.IsReserved &&
                    (ip.ProxmoxNodeId == node.Id ||
                     (node.ProxmoxClusterId != null && ip.ProxmoxNodeId == null && ip.ProxmoxClusterId == node.ProxmoxClusterId) ||
                     (ip.ProxmoxNodeId == null && ip.ProxmoxClusterId == null)), ct);
            if (!hasFreeIp)
                return ServiceResult<VirtualMachine>.Fail("No available IP addresses left in the selected IP group / IPAM pool.");
        }

        var (resolvedUsername, usernameError) = ResolveUsername(request.RootUsername, template.DefaultUsername);
        if (usernameError != null)
            return ServiceResult<VirtualMachine>.Fail(usernameError);

        var effectiveSshKey = template.OsFamily == OsFamily.Windows ? null : request.SshPublicKey?.Trim();

        var vm = new VirtualMachine
        {
            UserId = userId,
            ProjectId = request.ProjectId,
            ProxmoxNodeId = node.Id,
            VmPlanId = plan.Id,
            OsTemplateId = template.Id,
            Hostname = request.Hostname.Trim().ToLowerInvariant(),
            Status = VmStatus.Pending,
            RootUsername = resolvedUsername!,
            EncryptedInitialPassword = ProtectInitialPassword(request.RootPassword),
            InitialPasswordClearedAt = null,
            SshPublicKey = effectiveSshKey,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _db.VirtualMachines.Add(vm);
        await _db.SaveChangesAsync(ct);

        var assignedIp = await _ipam.AllocateIpAsync(node.Id, vm.Id, request.IpGroupId, request.IpAddressId, ct);
        if (assignedIp == null)
        {
            _db.VirtualMachines.Remove(vm);
            await _db.SaveChangesAsync(ct);
            return ServiceResult<VirtualMachine>.Fail("Failed to allocate IP address from pool.");
        }

        var payload = new ProvisioningPayload
        {
            RootPassword = request.RootPassword,
            SshPublicKey = effectiveSshKey,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim()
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

    public async Task<ServiceResult> RebuildVmAsync(string userId, Guid vmId, VmRebuildRequest request, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, isOwner, sharePerm) = await ResolveAccessAsync(userId, vmId, isAdmin, ct);
        if (vm == null) return ServiceResult.Fail("Virtual machine not found.");
        if (!isOwner && sharePerm != VmSharePermission.CoAdmin)
            return ServiceResult.Fail("Only the VM owner or a Co-Admin can rebuild this VM.");

        if (vm.Status is VmStatus.Provisioning or VmStatus.Rebuilding or VmStatus.Deleting)
            return ServiceResult.Fail("VM is currently busy with another operation.");

        var template = await _db.OsTemplates.FirstOrDefaultAsync(t =>
            t.Id == request.OsTemplateId &&
            t.IsActive &&
            t.ProxmoxClusterId == vm.ProxmoxNode.ProxmoxClusterId, ct);
        if (template == null) return ServiceResult.Fail("Selected OS template is not available in this cluster.");

        var plan = await _db.VmPlans.FirstOrDefaultAsync(p => p.Id == vm.VmPlanId, ct);
        var templateValidationError = ValidateTemplateRequirements(template, plan, request.RootPassword);
        if (templateValidationError != null)
            return ServiceResult.Fail(templateValidationError);

        var (resolvedUsername, usernameError) = ResolveUsername(request.RootUsername, template.DefaultUsername);
        if (usernameError != null)
            return ServiceResult.Fail(usernameError);

        var effectiveSshKey = template.OsFamily == OsFamily.Windows ? null : request.SshPublicKey?.Trim();

        vm.Status = VmStatus.Rebuilding;
        vm.OsTemplateId = template.Id;
        vm.RootUsername = resolvedUsername!;
        vm.EncryptedInitialPassword = ProtectInitialPassword(request.RootPassword);
        vm.InitialPasswordClearedAt = null;
        vm.SshPublicKey = effectiveSshKey;
        vm.UpdatedAt = DateTime.UtcNow;

        var payload = new ProvisioningPayload
        {
            NewOsTemplateId = template.Id,
            RootPassword = request.RootPassword,
            SshPublicKey = effectiveSshKey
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

    public async Task<ServiceResult> ResizeVmAsync(string userId, Guid vmId, Guid newPlanId, bool autoReboot = true, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, isOwner, sharePerm) = await ResolveAccessAsync(userId, vmId, isAdmin, ct);
        if (vm == null) return ServiceResult.Fail("Virtual machine not found.");
        if (!isOwner && sharePerm != VmSharePermission.CoAdmin)
            return ServiceResult.Fail("Only the VM owner, a Co-Admin, or an administrator can resize this VM.");

        if (vm.Status is VmStatus.Pending or VmStatus.Provisioning or VmStatus.Rebuilding or VmStatus.Deleting or VmStatus.Deleted)
            return ServiceResult.Fail("VM is currently busy or not provisioned.");

        if (vm.ProxmoxNode.HypervisorType != HypervisorType.Proxmox || !vm.ProxmoxVmId.HasValue)
            return ServiceResult.Fail("Plan resize is currently supported for provisioned Proxmox VMs.");

        var plan = await _db.VmPlans.FirstOrDefaultAsync(p => p.Id == newPlanId && p.IsActive, ct);
        if (plan == null) return ServiceResult.Fail("Selected VM profile is not available.");

        try
        {
            await ApplyProxmoxPlanResizeAsync(vm, plan, autoReboot, ct);
            vm.VmPlanId = plan.Id;
            vm.UpdatedAt = DateTime.UtcNow;
            RecordActivity(vm.Id, ProvisioningJobType.Resize, ProvisioningJobStatus.Completed,
                $"Resized to {plan.Name} ({plan.CpuCores} vCPU / {plan.MemoryMb} MB / {plan.DiskGb} GB)" + (autoReboot ? " + rebooted" : ""));
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Ok();
        }
        catch (Exception ex)
        {
            RecordActivity(vm.Id, ProvisioningJobType.Resize, ProvisioningJobStatus.Failed, null, ex.Message);
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Fail($"Failed to resize VM on Proxmox: {ex.Message}");
        }
    }

    private async Task ApplyProxmoxPlanResizeAsync(VirtualMachine vm, VmPlan plan, bool autoReboot, CancellationToken ct)
    {
        var node = vm.ProxmoxNode;
        var vmId = vm.ProxmoxVmId!.Value;
        var shouldRestart = autoReboot && vm.Status == VmStatus.Running;

        if (shouldRestart)
            await GracefulShutdownOrStopAsync(node, vmId, ct);

        await _proxmox.UpdateVmConfigAsync(node, vmId, new Dictionary<string, string>
        {
            ["sockets"] = "1",
            ["cores"] = plan.CpuCores.ToString(),
            ["memory"] = plan.MemoryMb.ToString(),
            ["balloon"] = "0"
        }, ct);

        await _proxmox.ResizeDiskAsync(node, vmId, "scsi0", plan.DiskGb, ct);

        if (shouldRestart)
        {
            var startUpid = await _proxmox.PowerActionAsync(node, vmId, VmPowerAction.Start, ct);
            if (!string.IsNullOrWhiteSpace(startUpid))
                await _proxmox.WaitForTaskAsync(node, startUpid, ct);
            vm.Status = VmStatus.Running;
        }
    }

    private async Task GracefulShutdownOrStopAsync(ProxmoxNode node, int vmId, CancellationToken ct)
    {
        try
        {
            var shutdownUpid = await _proxmox.PowerActionAsync(node, vmId, VmPowerAction.Shutdown, ct);
            if (!string.IsNullOrWhiteSpace(shutdownUpid))
                await _proxmox.WaitForTaskAsync(node, shutdownUpid, ct);
            return;
        }
        catch
        {
            var stopUpid = await _proxmox.PowerActionAsync(node, vmId, VmPowerAction.Stop, ct);
            if (!string.IsNullOrWhiteSpace(stopUpid))
                await _proxmox.WaitForTaskAsync(node, stopUpid, ct);
        }
    }

    public async Task<ServiceResult> MigrateVmAsync(string userId, Guid vmId, VmMigrateRequest request, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, isOwner, sharePerm) = await ResolveAccessAsync(userId, vmId, isAdmin, ct);
        if (vm == null) return ServiceResult.Fail("Virtual machine not found.");
        if (!isOwner && sharePerm != VmSharePermission.CoAdmin)
            return ServiceResult.Fail("Only the VM owner, Co-Admin, Project Admin, or System Admin can migrate this VM.");

        if (vm.ProxmoxNode.HypervisorType != HypervisorType.Proxmox || !vm.ProxmoxVmId.HasValue)
            return ServiceResult.Fail("Node migration is only supported for provisioned Proxmox VE virtual machines.");

        if (vm.Status is VmStatus.Pending or VmStatus.Provisioning or VmStatus.Rebuilding or VmStatus.Deleting or VmStatus.Deleted or VmStatus.Migrating)
            return ServiceResult.Fail($"VM cannot be migrated while in '{vm.Status}' state.");

        if (request.TargetNodeId == vm.ProxmoxNodeId)
            return ServiceResult.Fail("Selected target node is already the VM's current node.");

        var targetNode = await _db.ProxmoxNodes.FirstOrDefaultAsync(n =>
            n.Id == request.TargetNodeId &&
            n.IsActive &&
            n.HypervisorType == HypervisorType.Proxmox &&
            n.ProxmoxClusterId == vm.ProxmoxNode.ProxmoxClusterId, ct);
        if (targetNode == null)
            return ServiceResult.Fail("Target node must be an active Proxmox VE node in the same cluster.");

        var previousStatus = vm.Status;
        vm.Status = VmStatus.Migrating;
        vm.LastError = null;
        vm.UpdatedAt = DateTime.UtcNow;

        var payload = new ProvisioningPayload
        {
            TargetNodeId = targetNode.Id,
            TargetStorage = string.IsNullOrWhiteSpace(request.TargetStorage) ? targetNode.StoragePool : request.TargetStorage.Trim(),
            OnlineMigrate = request.Online,
            PreviousVmStatus = (int)previousStatus,
            TriggeredByUserId = userId
        };

        _db.ProvisioningJobs.Add(new ProvisioningJob
        {
            VirtualMachineId = vm.Id,
            JobType = ProvisioningJobType.Migrate,
            Status = ProvisioningJobStatus.Queued,
            PayloadJson = JsonSerializer.Serialize(payload),
            CreatedAt = DateTime.UtcNow
        });

        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> CreateSnapshotAsync(string userId, Guid vmId, string name, string? description, bool includeRam, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, err) = await ResolveProxmoxManageableVmAsync(userId, vmId, isAdmin, ct);
        if (err != null) return ServiceResult.Fail(err);

        var cleanName = new string(name.Trim().Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
        if (string.IsNullOrWhiteSpace(cleanName) || !char.IsLetter(cleanName[0]))
            return ServiceResult.Fail("Snapshot name must start with a letter and contain only letters, numbers, '-' or '_'.");

        try
        {
            var upid = await _proxmox.CreateSnapshotAsync(vm!.ProxmoxNode, vm.ProxmoxVmId!.Value, cleanName, description, includeRam, ct);
            if (!string.IsNullOrWhiteSpace(upid)) await _proxmox.WaitForTaskAsync(vm.ProxmoxNode, upid, ct);
            RecordActivity(vm.Id, ProvisioningJobType.Snapshot, ProvisioningJobStatus.Completed, $"Snapshot '{cleanName}' created ({upid})");
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Ok();
        }
        catch (Exception ex)
        {
            RecordActivity(vm!.Id, ProvisioningJobType.Snapshot, ProvisioningJobStatus.Failed, null, $"Create snapshot '{cleanName}': {ex.Message}");
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Fail($"Snapshot failed: {ex.Message}");
        }
    }

    public async Task<ServiceResult> RollbackSnapshotAsync(string userId, Guid vmId, string snapshotName, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, err) = await ResolveProxmoxManageableVmAsync(userId, vmId, isAdmin, ct);
        if (err != null) return ServiceResult.Fail(err);

        try
        {
            var upid = await _proxmox.RollbackSnapshotAsync(vm!.ProxmoxNode, vm.ProxmoxVmId!.Value, snapshotName.Trim(), ct);
            if (!string.IsNullOrWhiteSpace(upid)) await _proxmox.WaitForTaskAsync(vm.ProxmoxNode, upid, ct);
            RecordActivity(vm.Id, ProvisioningJobType.Snapshot, ProvisioningJobStatus.Completed, $"Rolled back to snapshot '{snapshotName}'");
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Ok();
        }
        catch (Exception ex)
        {
            RecordActivity(vm!.Id, ProvisioningJobType.Snapshot, ProvisioningJobStatus.Failed, null, $"Rollback '{snapshotName}': {ex.Message}");
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Fail($"Rollback failed: {ex.Message}");
        }
    }

    public async Task<ServiceResult> DeleteSnapshotAsync(string userId, Guid vmId, string snapshotName, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, err) = await ResolveProxmoxManageableVmAsync(userId, vmId, isAdmin, ct);
        if (err != null) return ServiceResult.Fail(err);

        try
        {
            var upid = await _proxmox.DeleteSnapshotAsync(vm!.ProxmoxNode, vm.ProxmoxVmId!.Value, snapshotName.Trim(), ct);
            if (!string.IsNullOrWhiteSpace(upid)) await _proxmox.WaitForTaskAsync(vm.ProxmoxNode, upid, ct);
            RecordActivity(vm.Id, ProvisioningJobType.Snapshot, ProvisioningJobStatus.Completed, $"Deleted snapshot '{snapshotName}'");
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Ok();
        }
        catch (Exception ex)
        {
            RecordActivity(vm!.Id, ProvisioningJobType.Snapshot, ProvisioningJobStatus.Failed, null, $"Delete snapshot '{snapshotName}': {ex.Message}");
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Fail($"Delete snapshot failed: {ex.Message}");
        }
    }

    public async Task<ServiceResult> CreateBackupAsync(string userId, Guid vmId, string storage, string mode = "snapshot", string? notes = null, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, err) = await ResolveProxmoxManageableVmAsync(userId, vmId, isAdmin, ct);
        if (err != null) return ServiceResult.Fail(err);
        if (string.IsNullOrWhiteSpace(storage)) return ServiceResult.Fail("Please select a backup storage target.");

        try
        {
            var upid = await _proxmox.CreateBackupAsync(vm!.ProxmoxNode, vm.ProxmoxVmId!.Value, storage, mode, notes, ct);
            RecordActivity(vm.Id, ProvisioningJobType.Backup, ProvisioningJobStatus.Completed, $"Backup started to {storage} ({mode}): {upid}");
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Ok();
        }
        catch (Exception ex)
        {
            RecordActivity(vm!.Id, ProvisioningJobType.Backup, ProvisioningJobStatus.Failed, null, $"Backup to {storage}: {ex.Message}");
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Fail($"Backup failed: {ex.Message}");
        }
    }

    public async Task<ServiceResult> RestoreBackupAsync(string userId, Guid vmId, string backupVolId, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, err) = await ResolveProxmoxManageableVmAsync(userId, vmId, isAdmin, ct);
        if (err != null) return ServiceResult.Fail(err);
        if (string.IsNullOrWhiteSpace(backupVolId)) return ServiceResult.Fail("Backup archive volume ID is required.");

        try
        {
            if (vm!.Status == VmStatus.Running)
                await GracefulShutdownOrStopAsync(vm.ProxmoxNode, vm.ProxmoxVmId!.Value, ct);

            var upid = await _proxmox.RestoreBackupAsync(vm.ProxmoxNode, vm.ProxmoxVmId!.Value, backupVolId, vm.ProxmoxNode.StoragePool, ct);
            if (!string.IsNullOrWhiteSpace(upid)) await _proxmox.WaitForTaskAsync(vm.ProxmoxNode, upid, ct);

            vm.Status = VmStatus.Stopped;
            vm.UpdatedAt = DateTime.UtcNow;
            RecordActivity(vm.Id, ProvisioningJobType.Backup, ProvisioningJobStatus.Completed, $"Restored from {backupVolId}");
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Ok();
        }
        catch (Exception ex)
        {
            RecordActivity(vm!.Id, ProvisioningJobType.Backup, ProvisioningJobStatus.Failed, null, $"Restore {backupVolId}: {ex.Message}");
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Fail($"Restore failed: {ex.Message}");
        }
    }

    private async Task<(VirtualMachine? Vm, string? Error)> ResolveProxmoxManageableVmAsync(string userId, Guid vmId, bool isAdmin, CancellationToken ct)
    {
        var (vm, isOwner, sharePerm) = await ResolveAccessAsync(userId, vmId, isAdmin, ct);
        if (vm == null) return (null, "Virtual machine not found.");
        if (!isOwner && sharePerm != VmSharePermission.CoAdmin)
            return (null, "Only the VM owner, a Co-Admin, or an administrator can manage snapshots and backups.");
        if (vm.Status is VmStatus.Pending or VmStatus.Provisioning or VmStatus.Rebuilding or VmStatus.Deleting or VmStatus.Deleted)
            return (null, "VM is currently busy or not provisioned.");
        if (vm.ProxmoxNode.HypervisorType != HypervisorType.Proxmox || !vm.ProxmoxVmId.HasValue)
            return (null, "Snapshots and PBS backups are supported for provisioned Proxmox VMs.");
        return (vm, null);
    }

    private void RecordActivity(Guid vmId, ProvisioningJobType type, ProvisioningJobStatus status, string? message, string? error = null)
    {
        _db.ProvisioningJobs.Add(new ProvisioningJob
        {
            VirtualMachineId = vmId,
            JobType = type,
            Status = status,
            ProxmoxUpid = message,
            ErrorMessage = error,
            CreatedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow
        });
    }

    public async Task<ServiceResult> DeleteVmAsync(string userId, Guid vmId, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, isOwner, _) = await ResolveAccessAsync(userId, vmId, isAdmin, ct);
        if (vm == null || !isOwner) return ServiceResult.Fail("Only the VM owner, a Project Admin/Owner, or an administrator can destroy this VM.");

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

    public async Task<ServiceResult> PowerActionAsync(string userId, Guid vmId, VmPowerAction action, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, isOwner, sharePerm) = await ResolveAccessAsync(userId, vmId, isAdmin, ct);
        if (vm == null) return ServiceResult.Fail("Virtual machine not found.");

        var isHyperV = vm.ProxmoxNode.HypervisorType == HypervisorType.HyperV;
        if ((!isHyperV && vm.ProxmoxVmId == null) || (isHyperV && string.IsNullOrWhiteSpace(vm.ExternalVmId)))
            return ServiceResult.Fail("Virtual machine is not yet provisioned.");

        if (!isOwner && sharePerm == VmSharePermission.Viewer)
            return ServiceResult.Fail("Viewers cannot control VM power state. Ask the owner for Operator or CoAdmin access.");

        try
        {
            if (isHyperV)
                await _hyperV.PowerActionAsync(vm.ProxmoxNode, vm.ExternalVmId!, action, ct);
            else
                await _proxmox.PowerActionAsync(vm.ProxmoxNode, vm.ProxmoxVmId!.Value, action, ct);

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

    public async Task<ServiceResult<ProxmoxVmStats>> GetVmStatsAsync(string userId, Guid vmId, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, _, _) = await ResolveAccessAsync(userId, vmId, isAdmin, ct);
        if (vm == null) return ServiceResult<ProxmoxVmStats>.Fail("VM not found.");

        var isHyperV = vm.ProxmoxNode.HypervisorType == HypervisorType.HyperV;
        if ((!isHyperV && vm.ProxmoxVmId == null) || (isHyperV && string.IsNullOrWhiteSpace(vm.ExternalVmId)))
            return ServiceResult<ProxmoxVmStats>.Fail("VM not yet provisioned.");

        try
        {
            var stats = isHyperV
                ? await _hyperV.GetVmStatsAsync(vm.ProxmoxNode, vm.ExternalVmId!, ct)
                : await _proxmox.GetVmStatsAsync(vm.ProxmoxNode, vm.ProxmoxVmId!.Value, ct);
            return ServiceResult<ProxmoxVmStats>.Ok(stats);
        }
        catch (Exception ex)
        {
            return ServiceResult<ProxmoxVmStats>.Fail(ex.Message);
        }
    }

    public async Task<ServiceResult<VirtualMachineShare>> ShareVmAsync(string ownerOrAdminUserId, Guid vmId, string targetEmail, VmSharePermission permission, bool isAdmin = false, CancellationToken ct = default)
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

    public async Task<ServiceResult> UnshareVmAsync(string ownerOrAdminUserId, Guid vmId, string targetUserId, bool isAdmin = false, CancellationToken ct = default)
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

    public async Task<ServiceResult<int>> ImportExistingVmsFromProxmoxAsync(string adminUserId, Guid? clusterId = null, Guid? nodeId = null, CancellationToken ct = default)
    {
        var nodesQuery = _db.ProxmoxNodes.Where(n =>
            n.IsActive &&
            n.HypervisorType != HypervisorType.ProxmoxBackupServer &&
            n.HypervisorType != HypervisorType.DockerHost);

        if (nodeId.HasValue)
            nodesQuery = nodesQuery.Where(n => n.Id == nodeId.Value);
        else if (clusterId.HasValue)
            nodesQuery = nodesQuery.Where(n => n.ProxmoxClusterId == clusterId.Value);

        var nodes = await nodesQuery.OrderBy(n => n.Id).ToListAsync(ct);
        if (!nodes.Any()) return ServiceResult<int>.Fail("No active Proxmox or Hyper-V compute nodes found.");

        var plans = await _db.VmPlans.OrderBy(p => p.CpuCores).ThenBy(p => p.MemoryMb).ToListAsync(ct);
        var defaultPlan = plans.FirstOrDefault();
        if (defaultPlan == null) return ServiceResult<int>.Fail("No VM plan exists in database.");

        var imported = 0;
        var errors = new List<string>();
        var clusterGroups = nodes.GroupBy(n => n.ProxmoxClusterId);

        foreach (var group in clusterGroups)
        {
            var groupClusterId = group.Key;
            var groupNodes = group.ToList();
            var groupNodeIds = groupNodes.Select(n => n.Id).ToList();

            var defaultTemplate = await _db.OsTemplates
                .Where(t => t.ProxmoxClusterId == groupClusterId)
                .OrderBy(t => t.SortOrder)
                .FirstOrDefaultAsync(ct)
                ?? await _db.OsTemplates.OrderBy(t => t.SortOrder).FirstOrDefaultAsync(ct);

            if (defaultTemplate == null) continue;

            // 1. Hyper-V hosts: each Windows Hyper-V host reports only its own local VMs via Get-VM,
            //    so we MUST query every Hyper-V node individually and bind VMs directly to that node.
            var hyperVNodes = groupNodes.Where(n => n.HypervisorType == HypervisorType.HyperV).ToList();
            if (hyperVNodes.Any())
            {
                var clusterHvNodeIds = groupClusterId.HasValue
                    ? await _db.ProxmoxNodes
                        .Where(n => n.ProxmoxClusterId == groupClusterId && n.HypervisorType == HypervisorType.HyperV)
                        .Select(n => n.Id)
                        .ToListAsync(ct)
                    : hyperVNodes.Select(n => n.Id).ToList();

                var existingHvVms = await _db.VirtualMachines
                    .Where(v => clusterHvNodeIds.Contains(v.ProxmoxNodeId) && v.ExternalVmId != null && v.Status != VmStatus.Deleted)
                    .ToListAsync(ct);
                var existingByExtId = existingHvVms
                    .GroupBy(v => v.ExternalVmId!, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                foreach (var hvNode in hyperVNodes)
                {
                    List<ProxmoxClusterVmInfo> hvVms;
                    try
                    {
                        hvVms = await _hyperV.ListClusterVmsAsync(hvNode, ct);
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"{hvNode.Name}: {ex.Message}");
                        continue;
                    }

                    foreach (var hvVm in hvVms.Where(x => !x.IsTemplate && !string.IsNullOrWhiteSpace(x.ExternalVmId)))
                    {
                        var extId = hvVm.ExternalVmId!.Trim();
                        var status = hvVm.Status.Equals("running", StringComparison.OrdinalIgnoreCase)
                            ? VmStatus.Running
                            : VmStatus.Stopped;

                        if (existingByExtId.TryGetValue(extId, out var existing))
                        {
                            // Keep host placement, hostname, and power state synced across Failover Cluster moves
                            var changed = false;
                            if (existing.ProxmoxNodeId != hvNode.Id)
                            {
                                existing.ProxmoxNodeId = hvNode.Id;
                                changed = true;
                            }
                            if (!string.Equals(existing.Hostname, hvVm.Name, StringComparison.Ordinal))
                            {
                                existing.Hostname = hvVm.Name;
                                changed = true;
                            }
                            if (existing.Status is VmStatus.Running or VmStatus.Stopped && existing.Status != status)
                            {
                                existing.Status = status;
                                changed = true;
                            }
                            if (changed) existing.UpdatedAt = DateTime.UtcNow;
                            continue;
                        }

                        var memMb = (int)Math.Max(512, hvVm.MaxMemBytes / (1024 * 1024));
                        var matchedPlan = plans.FirstOrDefault(p => p.CpuCores >= hvVm.MaxCpu && p.MemoryMb >= memMb)
                            ?? plans.Last();

                        var newVm = new VirtualMachine
                        {
                            UserId = adminUserId,
                            ProxmoxNodeId = hvNode.Id,
                            VmPlanId = matchedPlan.Id,
                            OsTemplateId = defaultTemplate.Id,
                            ProxmoxVmId = null,
                            ExternalVmId = extId,
                            Hostname = hvVm.Name,
                            Status = status,
                            RootUsername = "Administrator",
                            IsImported = true,
                            CreatedAt = DateTime.UtcNow,
                            UpdatedAt = DateTime.UtcNow
                        };
                        _db.VirtualMachines.Add(newVm);
                        existingByExtId[extId] = newVm;
                        imported++;
                    }
                }
            }

            // 2. Proxmox VE cluster nodes: /cluster/resources?type=vm returns all VMs across the cluster
            var proxmoxNodes = groupNodes.Where(n => n.HypervisorType == HypervisorType.Proxmox).ToList();
            if (proxmoxNodes.Any())
            {
                var probeNode = proxmoxNodes.First();
                List<ProxmoxClusterVmInfo> pveVms;
                try
                {
                    pveVms = await _proxmox.ListClusterVmsAsync(probeNode, ct);
                }
                catch (Exception ex)
                {
                    errors.Add($"{probeNode.Name}: {ex.Message}");
                    continue;
                }

                var pveNodeIds = proxmoxNodes.Select(n => n.Id).ToList();
                var existingVmIds = await _db.VirtualMachines
                    .Where(v => pveNodeIds.Contains(v.ProxmoxNodeId) && v.ProxmoxVmId != null && v.Status != VmStatus.Deleted)
                    .Select(v => v.ProxmoxVmId!.Value)
                    .ToHashSetAsync(ct);

                var nodesByName = proxmoxNodes.ToDictionary(n => n.NodeName, StringComparer.OrdinalIgnoreCase);

                foreach (var pveVm in pveVms.Where(x => !x.IsTemplate && x.Type.Equals("qemu", StringComparison.OrdinalIgnoreCase)))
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
                        ExternalVmId = null,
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
            }
        }

        await _db.SaveChangesAsync(ct);
        if (imported == 0 && errors.Count > 0 && (nodeId.HasValue || errors.Count == nodes.Count))
            return ServiceResult<int>.Fail(string.Join(" | ", errors));

        return ServiceResult<int>.Ok(imported);
    }

    public async Task<ServiceResult<string>> RevealInitialPasswordAsync(string userId, Guid vmId, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, isOwner, sharePerm) = await ResolveAccessAsync(userId, vmId, isAdmin, ct);
        if (vm == null) return ServiceResult<string>.Fail("Virtual machine not found.");
        if (!isOwner && sharePerm != VmSharePermission.CoAdmin)
            return ServiceResult<string>.Fail("Only the VM owner, Co-Admin, or administrator can view the initial password.");

        if (string.IsNullOrWhiteSpace(vm.EncryptedInitialPassword))
            return ServiceResult<string>.Fail("No stored initial password is available for this VM.");

        var plaintext = _protector.Unprotect(vm.EncryptedInitialPassword);
        return string.IsNullOrEmpty(plaintext)
            ? ServiceResult<string>.Fail("Stored password could not be decrypted.")
            : ServiceResult<string>.Ok(plaintext);
    }

    public async Task<ServiceResult> RemoveInitialPasswordAsync(string userId, Guid vmId, bool isAdmin = false, CancellationToken ct = default)
    {
        var (vm, isOwner, sharePerm) = await ResolveAccessAsync(userId, vmId, isAdmin, ct);
        if (vm == null) return ServiceResult.Fail("Virtual machine not found.");
        if (!isOwner && sharePerm != VmSharePermission.CoAdmin)
            return ServiceResult.Fail("Only the VM owner, Co-Admin, or administrator can remove the stored secret.");

        vm.EncryptedInitialPassword = null;
        vm.InitialPasswordClearedAt = DateTime.UtcNow;
        vm.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }
}
