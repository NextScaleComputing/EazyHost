using System.ComponentModel;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace EazyHost.Api.Mcp.Tools;

[McpServerToolType]
public sealed class VmMcpTools
{
    private readonly EazyHostDbContext _db;
    private readonly IVmService _vmService;
    private readonly IProxmoxService _proxmox;
    private readonly IMcpUserContext _user;

    public VmMcpTools(
        EazyHostDbContext db,
        IVmService vmService,
        IProxmoxService proxmox,
        IMcpUserContext user)
    {
        _db = db;
        _vmService = vmService;
        _proxmox = proxmox;
        _user = user;
    }

    [McpServerTool(Name = "list_vms", ReadOnly = true, Idempotent = true)]
    [Description("Lists virtual machines accessible to the caller. Admins see all non-deleted VMs by default (or only their own when includeAllForAdmin is false); standard users see owned and shared VMs.")]
    public async Task<string> ListVmsAsync(
        [Description("Optional status filter (e.g., Running, Stopped, Provisioning, Error).")] string? status = null,
        [Description("Optional node ID filter.")] Guid? nodeId = null,
        [Description("Optional project ID filter.")] Guid? projectId = null,
        [Description("For admins, include all users' VMs (default true). Ignored for non-admins.")] bool includeAllForAdmin = true,
        CancellationToken ct = default)
    {
        _user.RequireAuthenticated();

        var query = _db.VirtualMachines
            .AsNoTracking()
            .Include(v => v.User)
            .Include(v => v.VmPlan)
            .Include(v => v.OsTemplate)
            .Include(v => v.ProxmoxNode)
            .Include(v => v.AssignedIp)
            .Include(v => v.Project)
            .Where(v => v.Status != VmStatus.Deleted);

        if (!_user.IsAdmin || !includeAllForAdmin)
        {
            query = query.Where(v =>
                v.UserId == _user.UserId ||
                v.Shares.Any(s => s.SharedWithUserId == _user.UserId));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<VmStatus>(status, ignoreCase: true, out var parsedStatus))
                throw new McpException($"Invalid VM status '{status}'. Valid values: {string.Join(", ", Enum.GetNames<VmStatus>())}.");
            query = query.Where(v => v.Status == parsedStatus);
        }

        if (nodeId.HasValue)
            query = query.Where(v => v.ProxmoxNodeId == nodeId.Value);

        if (projectId.HasValue)
            query = query.Where(v => v.ProjectId == projectId.Value);

        var vms = await query
            .OrderByDescending(v => v.CreatedAt)
            .Select(v => new
            {
                v.Id,
                v.ProxmoxVmId,
                v.Hostname,
                Status = v.Status.ToString(),
                OwnerEmail = v.User.Email,
                ProjectId = v.ProjectId,
                ProjectName = v.Project != null ? v.Project.Name : null,
                PlanName = v.VmPlan.Name,
                v.VmPlan.CpuCores,
                v.VmPlan.MemoryMb,
                v.VmPlan.DiskGb,
                OsTemplateName = v.OsTemplate.Name,
                NodeId = v.ProxmoxNodeId,
                NodeName = v.ProxmoxNode.NodeName,
                Hypervisor = v.ProxmoxNode.HypervisorType.ToString(),
                IpAddress = v.AssignedIp != null ? v.AssignedIp.Address : null,
                Gateway = v.AssignedIp != null ? v.AssignedIp.Gateway : null,
                v.RootUsername,
                v.LastError,
                v.CreatedAt
            })
            .ToListAsync(ct);

        return McpJson.Serialize(new { count = vms.Count, vms });
    }

    [McpServerTool(Name = "get_vm", ReadOnly = true, Idempotent = true)]
    [Description("Gets detailed information about a single virtual machine, including hardware plan, IP address, owner, shares, and recent provisioning jobs.")]
    public async Task<string> GetVmAsync(
        [Description("The EazyHost VM GUID.")] Guid vmId,
        CancellationToken ct = default)
    {
        var vm = await LoadAccessibleVmAsync(vmId, requireOperator: false, ct);
        var isOwnerOrAdmin = _user.IsAdmin || vm.UserId == _user.UserId;
        var myShare = vm.Shares.FirstOrDefault(s => s.SharedWithUserId == _user.UserId);

        var recentJobs = await _db.ProvisioningJobs
            .AsNoTracking()
            .Where(j => j.VirtualMachineId == vm.Id)
            .OrderByDescending(j => j.CreatedAt)
            .Take(10)
            .Select(j => new
            {
                j.Id,
                Type = j.JobType.ToString(),
                Status = j.Status.ToString(),
                j.ProxmoxUpid,
                j.ErrorMessage,
                j.CreatedAt,
                j.CompletedAt
            })
            .ToListAsync(ct);

        return McpJson.Serialize(new
        {
            vm.Id,
            vm.ProxmoxVmId,
            vm.ExternalVmId,
            vm.Hostname,
            Status = vm.Status.ToString(),
            Owner = new { vm.User.Id, vm.User.FullName, vm.User.Email },
            MyPermission = isOwnerOrAdmin ? (_user.IsAdmin ? "Admin" : "Owner") : myShare?.Permission.ToString(),
            Project = vm.Project != null ? new { vm.Project.Id, vm.Project.Name } : null,
            Plan = new { vm.VmPlan.Id, vm.VmPlan.Name, vm.VmPlan.CpuCores, vm.VmPlan.MemoryMb, vm.VmPlan.DiskGb },
            OsTemplate = new { vm.OsTemplate.Id, vm.OsTemplate.Name, OsFamily = vm.OsTemplate.OsFamily.ToString() },
            Node = new { vm.ProxmoxNode.Id, vm.ProxmoxNode.Name, vm.ProxmoxNode.NodeName, Hypervisor = vm.ProxmoxNode.HypervisorType.ToString() },
            IpAddress = vm.AssignedIp?.Address,
            Gateway = vm.AssignedIp?.Gateway,
            vm.RootUsername,
            vm.IsImported,
            vm.LastError,
            vm.AlertsMutedUntilUtc,
            vm.CreatedAt,
            vm.UpdatedAt,
            Shares = isOwnerOrAdmin
                ? vm.Shares.Select(s => new { s.SharedWithUserId, Email = s.SharedWithUser.Email, FullName = s.SharedWithUser.FullName, Permission = s.Permission.ToString(), s.SharedAt }).ToList()
                : [],
            RecentJobs = recentJobs
        });
    }

    [McpServerTool(Name = "get_vm_stats", ReadOnly = true, Idempotent = true)]
    [Description("Fetches live CPU, memory, disk, network, and uptime telemetry for a virtual machine from its hypervisor.")]
    public async Task<string> GetVmStatsAsync(
        [Description("The EazyHost VM GUID.")] Guid vmId,
        CancellationToken ct = default)
    {
        _user.RequireAuthenticated();
        var res = await _vmService.GetVmStatsAsync(_user.UserId, vmId, _user.IsAdmin, ct);
        if (!res.Success)
            throw new McpException(res.Error ?? "Failed to retrieve VM stats.");

        return McpJson.Serialize(res.Data);
    }

    [McpServerTool(Name = "deploy_vm", Destructive = false)]
    [Description("Queues provisioning of a new virtual machine. Use list_vm_plans, list_os_templates, and list_clusters/list_nodes to find valid IDs first.")]
    public async Task<string> DeployVmAsync(
        [Description("Hostname for the new VM (e.g., web-01).")] string hostname,
        [Description("VM plan GUID from list_vm_plans.")] Guid vmPlanId,
        [Description("OS template GUID from list_os_templates.")] Guid osTemplateId,
        [Description("Initial root/administrator password for Cloud-Init / Cloudbase-Init.")] string rootPassword,
        [Description("Optional initial username (defaults to template default, e.g., ubuntu or Administrator).")] string? rootUsername = null,
        [Description("Optional SSH public key to inject.")] string? sshPublicKey = null,
        [Description("Optional target cluster GUID.")] Guid? clusterId = null,
        [Description("Optional target Proxmox/Hyper-V node GUID.")] Guid? nodeId = null,
        [Description("Optional project GUID to associate with the VM.")] Guid? projectId = null,
        [Description("Optional IP group GUID for IP allocation.")] Guid? ipGroupId = null,
        [Description("Optional specific IP address GUID to assign.")] Guid? ipAddressId = null,
        [Description("Optional notes/description for the VM.")] string? notes = null,
        CancellationToken ct = default)
    {
        _user.RequireWrite();

        var request = new VmDeployRequest
        {
            Hostname = hostname,
            VmPlanId = vmPlanId,
            OsTemplateId = osTemplateId,
            RootPassword = rootPassword,
            RootUsername = rootUsername,
            SshPublicKey = sshPublicKey,
            ClusterId = clusterId,
            ProxmoxNodeId = nodeId,
            ProjectId = projectId,
            IpGroupId = ipGroupId,
            IpAddressId = ipAddressId,
            Notes = notes
        };

        var res = await _vmService.DeployVmAsync(_user.UserId, request, ct);
        if (!res.Success || res.Data == null)
            throw new McpException(res.Error ?? "Failed to deploy VM.");

        return McpJson.Serialize(new
        {
            res.Data.Id,
            res.Data.Hostname,
            Status = res.Data.Status.ToString(),
            Message = "VM provisioning queued."
        });
    }

    [McpServerTool(Name = "vm_power_action", Destructive = true)]
    [Description("Sends a power command (Start, Stop, Shutdown, or Reboot) to a virtual machine.")]
    public async Task<string> PowerActionAsync(
        [Description("The EazyHost VM GUID.")] Guid vmId,
        [Description("Power action: Start, Stop, Shutdown, or Reboot.")] string action,
        CancellationToken ct = default)
    {
        _user.RequireWrite();

        if (!Enum.TryParse<VmPowerAction>(action, ignoreCase: true, out var parsedAction))
            throw new McpException($"Invalid power action '{action}'. Valid values: {string.Join(", ", Enum.GetNames<VmPowerAction>())}.");

        var res = await _vmService.PowerActionAsync(_user.UserId, vmId, parsedAction, _user.IsAdmin, ct);
        if (!res.Success)
            throw new McpException(res.Error ?? $"Failed to execute power action '{parsedAction}'.");

        return McpJson.Serialize(new { vmId, action = parsedAction.ToString(), message = $"Sent '{parsedAction}' command." });
    }

    [McpServerTool(Name = "resize_vm", Destructive = true)]
    [Description("Resizes a virtual machine to a new VM plan (CPU, RAM, disk).")]
    public async Task<string> ResizeVmAsync(
        [Description("The EazyHost VM GUID.")] Guid vmId,
        [Description("Target VM plan GUID from list_vm_plans.")] Guid newPlanId,
        [Description("Whether to automatically reboot the VM to apply hardware changes (default true).")] bool autoReboot = true,
        CancellationToken ct = default)
    {
        _user.RequireWrite();

        var res = await _vmService.ResizeVmAsync(_user.UserId, vmId, newPlanId, autoReboot, _user.IsAdmin, ct);
        if (!res.Success)
            throw new McpException(res.Error ?? "Failed to resize VM.");

        return McpJson.Serialize(new { vmId, newPlanId, autoReboot, message = "VM resize queued." });
    }

    [McpServerTool(Name = "rebuild_vm", Destructive = true)]
    [Description("Rebuilds (reinstalls) a virtual machine with a new OS template. Destroys existing VM disk data.")]
    public async Task<string> RebuildVmAsync(
        [Description("The EazyHost VM GUID.")] Guid vmId,
        [Description("Target OS template GUID from list_os_templates.")] Guid osTemplateId,
        [Description("New root/administrator password.")] string rootPassword,
        [Description("Optional root username override.")] string? rootUsername = null,
        [Description("Optional SSH public key.")] string? sshPublicKey = null,
        CancellationToken ct = default)
    {
        _user.RequireWrite();

        var request = new VmRebuildRequest
        {
            OsTemplateId = osTemplateId,
            RootPassword = rootPassword,
            RootUsername = rootUsername,
            SshPublicKey = sshPublicKey
        };

        var res = await _vmService.RebuildVmAsync(_user.UserId, vmId, request, _user.IsAdmin, ct);
        if (!res.Success)
            throw new McpException(res.Error ?? "Failed to rebuild VM.");

        return McpJson.Serialize(new { vmId, osTemplateId, message = "OS rebuild queued." });
    }

    [McpServerTool(Name = "migrate_vm", Destructive = false)]
    [Description("Queues migration of a virtual machine to a different target node.")]
    public async Task<string> MigrateVmAsync(
        [Description("The EazyHost VM GUID.")] Guid vmId,
        [Description("Destination node GUID.")] Guid targetNodeId,
        [Description("Optional destination storage pool name.")] string? targetStorage = null,
        [Description("Whether to perform live/online migration when supported (default true).")] bool online = true,
        CancellationToken ct = default)
    {
        _user.RequireWrite();

        var request = new VmMigrateRequest
        {
            TargetNodeId = targetNodeId,
            TargetStorage = targetStorage,
            Online = online
        };

        var res = await _vmService.MigrateVmAsync(_user.UserId, vmId, request, _user.IsAdmin, ct);
        if (!res.Success)
            throw new McpException(res.Error ?? "Failed to queue VM migration.");

        return McpJson.Serialize(new { vmId, targetNodeId, online, message = "VM migration queued." });
    }

    [McpServerTool(Name = "delete_vm", Destructive = true)]
    [Description("Queues permanent deletion of a virtual machine and releases its assigned IP address.")]
    public async Task<string> DeleteVmAsync(
        [Description("The EazyHost VM GUID.")] Guid vmId,
        CancellationToken ct = default)
    {
        _user.RequireWrite();

        var res = await _vmService.DeleteVmAsync(_user.UserId, vmId, _user.IsAdmin, ct);
        if (!res.Success)
            throw new McpException(res.Error ?? "Failed to delete VM.");

        return McpJson.Serialize(new { vmId, message = "VM deletion queued." });
    }

    [McpServerTool(Name = "list_vm_snapshots", ReadOnly = true, Idempotent = true)]
    [Description("Lists snapshots currently stored on the hypervisor for a Proxmox virtual machine.")]
    public async Task<string> ListVmSnapshotsAsync(
        [Description("The EazyHost VM GUID.")] Guid vmId,
        CancellationToken ct = default)
    {
        var vm = await LoadAccessibleVmAsync(vmId, requireOperator: false, ct);
        if (vm.ProxmoxVmId == null)
            throw new McpException("VM is not provisioned on Proxmox yet.");

        var snapshots = await _proxmox.ListSnapshotsAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value, ct);
        return McpJson.Serialize(new { vmId, count = snapshots.Count, snapshots });
    }

    [McpServerTool(Name = "create_vm_snapshot", Destructive = false)]
    [Description("Creates a named snapshot of a virtual machine.")]
    public async Task<string> CreateVmSnapshotAsync(
        [Description("The EazyHost VM GUID.")] Guid vmId,
        [Description("Snapshot name (alphanumeric, dashes, or underscores).")] string name,
        [Description("Optional snapshot description.")] string? description = null,
        [Description("Include VM RAM state in the snapshot (default false).")] bool includeRam = false,
        CancellationToken ct = default)
    {
        _user.RequireWrite();

        var res = await _vmService.CreateSnapshotAsync(_user.UserId, vmId, name, description, includeRam, _user.IsAdmin, ct);
        if (!res.Success)
            throw new McpException(res.Error ?? "Failed to create snapshot.");

        return McpJson.Serialize(new { vmId, name, includeRam, message = $"Snapshot '{name}' created." });
    }

    [McpServerTool(Name = "rollback_vm_snapshot", Destructive = true)]
    [Description("Rolls back a virtual machine to a previous snapshot. Discards disk changes made after that snapshot.")]
    public async Task<string> RollbackVmSnapshotAsync(
        [Description("The EazyHost VM GUID.")] Guid vmId,
        [Description("Name of the snapshot to roll back to.")] string snapshotName,
        CancellationToken ct = default)
    {
        _user.RequireWrite();

        var res = await _vmService.RollbackSnapshotAsync(_user.UserId, vmId, snapshotName, _user.IsAdmin, ct);
        if (!res.Success)
            throw new McpException(res.Error ?? "Failed to rollback snapshot.");

        return McpJson.Serialize(new { vmId, snapshotName, message = $"Rolled back to snapshot '{snapshotName}'." });
    }

    [McpServerTool(Name = "delete_vm_snapshot", Destructive = true)]
    [Description("Deletes an existing snapshot from a virtual machine.")]
    public async Task<string> DeleteVmSnapshotAsync(
        [Description("The EazyHost VM GUID.")] Guid vmId,
        [Description("Name of the snapshot to delete.")] string snapshotName,
        CancellationToken ct = default)
    {
        _user.RequireWrite();

        var res = await _vmService.DeleteSnapshotAsync(_user.UserId, vmId, snapshotName, _user.IsAdmin, ct);
        if (!res.Success)
            throw new McpException(res.Error ?? "Failed to delete snapshot.");

        return McpJson.Serialize(new { vmId, snapshotName, message = $"Snapshot '{snapshotName}' deleted." });
    }

    [McpServerTool(Name = "list_vm_backups", ReadOnly = true, Idempotent = true)]
    [Description("Lists backups available on Proxmox backup storages for a virtual machine.")]
    public async Task<string> ListVmBackupsAsync(
        [Description("The EazyHost VM GUID.")] Guid vmId,
        CancellationToken ct = default)
    {
        var vm = await LoadAccessibleVmAsync(vmId, requireOperator: false, ct);
        if (vm.ProxmoxVmId == null)
            throw new McpException("VM is not provisioned on Proxmox yet.");

        var backups = await _proxmox.ListVmBackupsAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value, ct);
        return McpJson.Serialize(new { vmId, count = backups.Count, backups });
    }

    [McpServerTool(Name = "create_vm_backup", Destructive = false)]
    [Description("Creates a backup of a virtual machine onto a Proxmox backup storage.")]
    public async Task<string> CreateVmBackupAsync(
        [Description("The EazyHost VM GUID.")] Guid vmId,
        [Description("Target Proxmox backup storage name (e.g., local or pbs-backup).")] string storage,
        [Description("Backup mode: snapshot (default), suspend, or stop.")] string mode = "snapshot",
        [Description("Optional backup notes.")] string? notes = null,
        CancellationToken ct = default)
    {
        _user.RequireWrite();

        var res = await _vmService.CreateBackupAsync(_user.UserId, vmId, storage, mode, notes, _user.IsAdmin, ct);
        if (!res.Success)
            throw new McpException(res.Error ?? "Failed to create VM backup.");

        return McpJson.Serialize(new { vmId, storage, mode, message = "VM backup started." });
    }

    private async Task<VirtualMachine> LoadAccessibleVmAsync(Guid vmId, bool requireOperator, CancellationToken ct)
    {
        _user.RequireAuthenticated();

        var vm = await _db.VirtualMachines
            .AsNoTracking()
            .Include(v => v.User)
            .Include(v => v.Project)
            .Include(v => v.VmPlan)
            .Include(v => v.OsTemplate)
            .Include(v => v.AssignedIp)
            .Include(v => v.ProxmoxNode)
            .Include(v => v.Shares).ThenInclude(s => s.SharedWithUser)
            .FirstOrDefaultAsync(v => v.Id == vmId && v.Status != VmStatus.Deleted, ct);

        if (vm == null)
            throw new McpException($"VM '{vmId}' was not found.");

        if (_user.IsAdmin || vm.UserId == _user.UserId)
            return vm;

        var share = vm.Shares.FirstOrDefault(s => s.SharedWithUserId == _user.UserId);
        if (share == null || (requireOperator && share.Permission == VmSharePermission.Viewer))
            throw new McpException($"You do not have permission to access VM '{vmId}'.");

        return vm;
    }
}
