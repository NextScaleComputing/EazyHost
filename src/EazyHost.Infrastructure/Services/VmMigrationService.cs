using System.Text.RegularExpressions;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Infrastructure.Services;

public sealed class VmMigrationService : IVmMigrationService
{
    private static readonly Regex InvalidNameChars = new(@"[^a-zA-Z0-9\-\.]", RegexOptions.Compiled);
    private static readonly Regex MultiDash = new(@"-{2,}", RegexOptions.Compiled);

    private readonly EazyHostDbContext _db;
    private readonly IHyperVService _hyperV;
    private readonly ISecretProtector _protector;
    private readonly ProxmoxSshMigrationRunner _sshRunner;

    public VmMigrationService(
        EazyHostDbContext db,
        IHyperVService hyperV,
        ISecretProtector protector,
        ProxmoxSshMigrationRunner sshRunner)
    {
        _db = db;
        _hyperV = hyperV;
        _protector = protector;
        _sshRunner = sshRunner;
    }

    public async Task<ServiceResult<HyperVVmInspection>> InspectHyperVVmAsync(Guid sourceNodeId, string externalVmId, CancellationToken ct = default)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(
            n => n.Id == sourceNodeId && n.IsActive && n.HypervisorType == HypervisorType.HyperV, ct);
        if (node == null)
            return ServiceResult<HyperVVmInspection>.Fail("Source Hyper-V host was not found or is inactive.");

        if (string.IsNullOrWhiteSpace(externalVmId))
            return ServiceResult<HyperVVmInspection>.Fail("Hyper-V VM identifier is required.");

        try
        {
            var inspection = await _hyperV.InspectVmAsync(node, externalVmId.Trim(), ct);
            return ServiceResult<HyperVVmInspection>.Ok(inspection);
        }
        catch (Exception ex)
        {
            return ServiceResult<HyperVVmInspection>.Fail(ex.Message);
        }
    }

    public async Task<ServiceResult<VmMigrationJob>> QueueSingleMigrationAsync(
        string userId,
        bool isAdmin,
        CreateVmMigrationRequest request,
        CancellationToken ct = default)
    {
        VirtualMachine? sourceVm = null;
        if (request.SourceVirtualMachineId.HasValue)
        {
            sourceVm = await _db.VirtualMachines
                .Include(v => v.ProxmoxNode)
                .Include(v => v.Shares)
                .Include(v => v.Project).ThenInclude(p => p!.Members)
                .FirstOrDefaultAsync(v => v.Id == request.SourceVirtualMachineId.Value && v.Status != VmStatus.Deleted, ct);

            if (sourceVm == null)
                return ServiceResult<VmMigrationJob>.Fail("Source virtual machine was not found.");

            if (!isAdmin && !CanUserManageVm(userId, sourceVm))
                return ServiceResult<VmMigrationJob>.Fail("Only the VM owner, Co-Admin, Project Admin, or System Admin can copy this VM to Proxmox.");

            request.SourceNodeId = sourceVm.ProxmoxNodeId;
            if (string.IsNullOrWhiteSpace(request.SourceExternalVmId))
                request.SourceExternalVmId = sourceVm.ExternalVmId ?? string.Empty;
            if (string.IsNullOrWhiteSpace(request.SourceVmName))
                request.SourceVmName = sourceVm.Hostname;
            request.ProjectId ??= sourceVm.ProjectId;
        }
        else if (!isAdmin)
        {
            return ServiceResult<VmMigrationJob>.Fail("Only administrators can copy unimported Hyper-V VMs.");
        }

        var sourceNode = await _db.ProxmoxNodes.FirstOrDefaultAsync(
            n => n.Id == request.SourceNodeId && n.IsActive && n.HypervisorType == HypervisorType.HyperV, ct);
        if (sourceNode == null)
            return ServiceResult<VmMigrationJob>.Fail("Source Hyper-V host was not found or is inactive.");

        if (string.IsNullOrWhiteSpace(request.SourceExternalVmId))
            return ServiceResult<VmMigrationJob>.Fail("Source Hyper-V VM GUID is missing.");

        var targetNode = await _db.ProxmoxNodes.FirstOrDefaultAsync(
            n => n.Id == request.TargetNodeId && n.IsActive && n.HypervisorType == HypervisorType.Proxmox, ct);
        if (targetNode == null)
            return ServiceResult<VmMigrationJob>.Fail("Target Proxmox VE node was not found or is inactive.");

        var sshCheck = ValidateSshConfig(targetNode);
        if (!sshCheck.Success)
            return ServiceResult<VmMigrationJob>.Fail(sshCheck.Error!);

        var hasActiveDuplicate = await _db.VmMigrationJobs.AnyAsync(j =>
            j.SourceNodeId == sourceNode.Id &&
            j.SourceExternalVmId == request.SourceExternalVmId.Trim() &&
            (j.Status == VmMigrationStatus.Queued || j.Status == VmMigrationStatus.Running), ct);
        if (hasActiveDuplicate)
            return ServiceResult<VmMigrationJob>.Fail("A migration copy job is already queued or running for this Hyper-V VM.");

        var sourceName = string.IsNullOrWhiteSpace(request.SourceVmName) ? request.SourceExternalVmId : request.SourceVmName.Trim();
        var targetName = SanitizeProxmoxVmName(string.IsNullOrWhiteSpace(request.TargetVmName) ? sourceName : request.TargetVmName);

        var job = new VmMigrationJob
        {
            SourceNodeId = sourceNode.Id,
            SourceVirtualMachineId = sourceVm?.Id,
            SourceExternalVmId = request.SourceExternalVmId.Trim(),
            SourceVmName = sourceName,
            TargetNodeId = targetNode.Id,
            TargetVmName = targetName,
            TargetStorage = string.IsNullOrWhiteSpace(request.TargetStorage) ? targetNode.StoragePool : request.TargetStorage.Trim(),
            TargetBridge = string.IsNullOrWhiteSpace(request.TargetBridge) ? targetNode.BridgeName : request.TargetBridge.Trim(),
            TargetVlanTag = request.TargetVlanTag is > 0 and <= 4094 ? request.TargetVlanTag : null,
            StagingPath = ProxmoxSshMigrationRunner.NormalizeStagingPath(
                string.IsNullOrWhiteSpace(request.StagingPath) ? targetNode.MigrationStagingPath : request.StagingPath),
            GuestProfile = request.GuestProfile,
            PreserveMacAddress = request.PreserveMacAddress,
            AutoStartTarget = request.AutoStartTarget,
            ProjectId = request.ProjectId,
            OverrideCpuCores = request.OverrideCpuCores is > 0 ? request.OverrideCpuCores : null,
            OverrideMemoryMb = request.OverrideMemoryMb is >= 256 ? request.OverrideMemoryMb : null,
            Status = VmMigrationStatus.Queued,
            Stage = VmMigrationStage.Queued,
            StatusMessage = "Queued for sequential cold copy",
            TriggeredByUserId = userId,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _db.VmMigrationJobs.Add(job);
        await _db.SaveChangesAsync(ct);

        return ServiceResult<VmMigrationJob>.Ok(job);
    }

    public async Task<ServiceResult<List<VmMigrationJob>>> QueueBatchMigrationAsync(
        string userId,
        BatchCreateVmMigrationRequest request,
        CancellationToken ct = default)
    {
        if (request.Vms == null || request.Vms.Count == 0)
            return ServiceResult<List<VmMigrationJob>>.Fail("Select at least one Hyper-V VM to copy.");

        var created = new List<VmMigrationJob>();
        var errors = new List<string>();

        foreach (var item in request.Vms)
        {
            var res = await QueueSingleMigrationAsync(userId, isAdmin: true, new CreateVmMigrationRequest
            {
                SourceNodeId = request.SourceNodeId,
                SourceVirtualMachineId = item.ExistingVirtualMachineId,
                SourceExternalVmId = item.ExternalVmId,
                SourceVmName = item.Name,
                TargetNodeId = request.TargetNodeId,
                TargetVmName = string.IsNullOrWhiteSpace(item.TargetVmName) ? item.Name : item.TargetVmName,
                TargetStorage = request.TargetStorage,
                TargetBridge = request.TargetBridge,
                TargetVlanTag = request.TargetVlanTag,
                StagingPath = request.StagingPath,
                GuestProfile = item.GuestProfile ?? request.GuestProfile,
                PreserveMacAddress = request.PreserveMacAddress,
                AutoStartTarget = request.AutoStartTarget,
                ProjectId = request.ProjectId
            }, ct);

            if (res.Success && res.Data != null)
                created.Add(res.Data);
            else if (!string.IsNullOrWhiteSpace(res.Error))
                errors.Add($"{item.Name}: {res.Error}");
        }

        if (created.Count == 0)
            return ServiceResult<List<VmMigrationJob>>.Fail(string.Join(" | ", errors));

        return ServiceResult<List<VmMigrationJob>>.Ok(created);
    }

    public Task<List<VmMigrationJob>> GetJobsAsync(Guid? sourceVmId = null, int take = 50, CancellationToken ct = default)
    {
        var query = _db.VmMigrationJobs
            .Include(j => j.SourceNode)
            .Include(j => j.TargetNode)
            .Include(j => j.SourceVirtualMachine)
            .Include(j => j.TargetVirtualMachine)
            .Include(j => j.TriggeredByUser)
            .AsQueryable();

        if (sourceVmId.HasValue)
            query = query.Where(j => j.SourceVirtualMachineId == sourceVmId.Value);

        return query
            .OrderByDescending(j => j.CreatedAt)
            .Take(Math.Clamp(take, 1, 200))
            .ToListAsync(ct);
    }

    public Task<VmMigrationJob?> GetJobAsync(Guid jobId, CancellationToken ct = default) =>
        _db.VmMigrationJobs
            .Include(j => j.SourceNode)
            .Include(j => j.TargetNode)
            .Include(j => j.SourceVirtualMachine)
            .Include(j => j.TargetVirtualMachine)
            .Include(j => j.TriggeredByUser)
            .FirstOrDefaultAsync(j => j.Id == jobId, ct);

    public async Task<ServiceResult> CancelJobAsync(Guid jobId, string userId, bool isAdmin, CancellationToken ct = default)
    {
        var job = await _db.VmMigrationJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (job == null) return ServiceResult.Fail("Migration job not found.");

        if (!isAdmin && job.TriggeredByUserId != userId)
            return ServiceResult.Fail("You do not have permission to cancel this migration job.");

        if (job.Status == VmMigrationStatus.Queued)
        {
            job.Status = VmMigrationStatus.Cancelled;
            job.Stage = VmMigrationStage.Cancelled;
            job.StatusMessage = "Cancelled before starting";
            job.CancelRequested = true;
            job.CompletedAt = DateTime.UtcNow;
            job.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Ok();
        }

        if (job.Status == VmMigrationStatus.Running)
        {
            job.CancelRequested = true;
            job.StatusMessage = "Cancellation requested — stopping transfer and cleaning up...";
            job.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            return ServiceResult.Ok();
        }

        return ServiceResult.Fail($"Job is already in terminal state '{job.Status}'.");
    }

    public async Task<ServiceResult<VmMigrationJob>> RetryJobAsync(Guid jobId, string userId, bool isAdmin, CancellationToken ct = default)
    {
        var prev = await _db.VmMigrationJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (prev == null) return ServiceResult<VmMigrationJob>.Fail("Migration job not found.");

        if (!isAdmin && prev.TriggeredByUserId != userId)
            return ServiceResult<VmMigrationJob>.Fail("You do not have permission to retry this migration job.");

        if (prev.Status is not (VmMigrationStatus.Failed or VmMigrationStatus.Cancelled))
            return ServiceResult<VmMigrationJob>.Fail("Only failed or cancelled jobs can be retried.");

        return await QueueSingleMigrationAsync(userId, isAdmin, new CreateVmMigrationRequest
        {
            SourceNodeId = prev.SourceNodeId,
            SourceVirtualMachineId = prev.SourceVirtualMachineId,
            SourceExternalVmId = prev.SourceExternalVmId,
            SourceVmName = prev.SourceVmName,
            TargetNodeId = prev.TargetNodeId,
            TargetVmName = prev.TargetVmName,
            TargetStorage = prev.TargetStorage,
            TargetBridge = prev.TargetBridge,
            TargetVlanTag = prev.TargetVlanTag,
            StagingPath = prev.StagingPath,
            GuestProfile = prev.GuestProfile,
            PreserveMacAddress = prev.PreserveMacAddress,
            AutoStartTarget = prev.AutoStartTarget,
            ProjectId = prev.ProjectId,
            OverrideCpuCores = prev.OverrideCpuCores,
            OverrideMemoryMb = prev.OverrideMemoryMb
        }, ct);
    }

    public async Task<ServiceResult<ProxmoxSshTestResult>> TestProxmoxSshAsync(Guid targetNodeId, string? stagingPath = null, CancellationToken ct = default)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(
            n => n.Id == targetNodeId && n.HypervisorType == HypervisorType.Proxmox, ct);
        if (node == null)
            return ServiceResult<ProxmoxSshTestResult>.Fail("Proxmox VE node not found.");

        var validation = ValidateSshConfig(node);
        if (!validation.Success)
            return ServiceResult<ProxmoxSshTestResult>.Fail(validation.Error!);

        var ssh = ResolveProxmoxSshCredentials(node);
        var path = ProxmoxSshMigrationRunner.NormalizeStagingPath(
            string.IsNullOrWhiteSpace(stagingPath) ? node.MigrationStagingPath : stagingPath);

        var result = await _sshRunner.TestConnectionAsync(ssh, path, ct);
        return ServiceResult<ProxmoxSshTestResult>.Ok(result);
    }

    public ProxmoxSshConnectionInfo ResolveProxmoxSshCredentials(ProxmoxNode node)
    {
        var rawHost = (node.Host ?? string.Empty).Trim();
        if (Uri.TryCreate(rawHost.Contains("://") ? rawHost : $"https://{rawHost}", UriKind.Absolute, out var uri) &&
            !string.IsNullOrWhiteSpace(uri.Host))
        {
            rawHost = uri.Host;
        }

        var username = !string.IsNullOrWhiteSpace(node.SshUsername)
            ? node.SshUsername.Trim()
            : ExtractLinuxUsername(node.Username);

        var sshPass = !string.IsNullOrWhiteSpace(node.EncryptedSshPassword)
            ? _protector.Unprotect(node.EncryptedSshPassword)
            : string.Empty;
        if (string.IsNullOrWhiteSpace(sshPass))
            sshPass = node.Password;

        var sshKey = !string.IsNullOrWhiteSpace(node.EncryptedSshPrivateKey)
            ? _protector.Unprotect(node.EncryptedSshPrivateKey)
            : null;

        return new ProxmoxSshConnectionInfo
        {
            Host = rawHost,
            Port = node.SshPort > 0 ? node.SshPort : 22,
            Username = username,
            Password = sshPass,
            PrivateKey = string.IsNullOrWhiteSpace(sshKey) ? null : sshKey
        };
    }

    private ServiceResult ValidateSshConfig(ProxmoxNode targetNode)
    {
        var ssh = ResolveProxmoxSshCredentials(targetNode);
        if (string.IsNullOrWhiteSpace(ssh.Host))
            return ServiceResult.Fail($"Target Proxmox node '{targetNode.Name}' has no host address configured.");

        if (string.IsNullOrWhiteSpace(ssh.Password) && string.IsNullOrWhiteSpace(ssh.PrivateKey))
            return ServiceResult.Fail($"Target Proxmox node '{targetNode.Name}' has no SSH password or private key configured. Edit the node under Settings → Nodes & Hosts to add SSH credentials.");

        return ServiceResult.Ok();
    }

    private static string ExtractLinuxUsername(string? proxmoxUsername)
    {
        if (string.IsNullOrWhiteSpace(proxmoxUsername)) return "root";
        var u = proxmoxUsername.Trim();
        var atIdx = u.IndexOf('@');
        if (atIdx > 0) u = u[..atIdx];
        return string.IsNullOrWhiteSpace(u) ? "root" : u;
    }

    private static bool CanUserManageVm(string userId, VirtualMachine vm)
    {
        if (vm.UserId == userId) return true;
        if (vm.Shares.Any(s => s.SharedWithUserId == userId && s.Permission == VmSharePermission.CoAdmin)) return true;
        if (vm.Project?.Members.Any(m => m.UserId == userId && m.Role >= ProjectRole.Admin) == true) return true;
        return false;
    }

    public static string SanitizeProxmoxVmName(string? name)
    {
        var raw = (name ?? string.Empty).Trim().Replace(' ', '-').Replace('_', '-');
        var cleaned = InvalidNameChars.Replace(raw, string.Empty);
        cleaned = MultiDash.Replace(cleaned, "-").Trim('-', '.');
        if (cleaned.Length > 63) cleaned = cleaned[..63].TrimEnd('-', '.');
        return string.IsNullOrWhiteSpace(cleaned) ? $"migrated-{Random.Shared.Next(1000, 9999)}" : cleaned;
    }
}
