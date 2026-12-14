using System.Text;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EazyHost.Infrastructure.Workers;

public sealed class VmMigrationWorker : BackgroundService
{
    private const int MaxLogChars = 128_000;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<VmMigrationWorker> _logger;

    public VmMigrationWorker(IServiceScopeFactory scopeFactory, ILogger<VmMigrationWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("EazyHost VmMigrationWorker started.");
        await RecoverInterruptedJobsAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessNextMigrationAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error in VmMigrationWorker loop.");
            }

            await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
        }
    }

    private async Task RecoverInterruptedJobsAsync(CancellationToken ct)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<EazyHostDbContext>();
            var stale = await db.VmMigrationJobs
                .Where(j => j.Status == VmMigrationStatus.Running)
                .ToListAsync(ct);

            foreach (var job in stale)
            {
                job.Status = VmMigrationStatus.Failed;
                job.Stage = VmMigrationStage.Failed;
                job.ErrorMessage = "Migration was interrupted by an EazyHost service restart. Click Retry to run again.";
                job.StatusMessage = "Interrupted by service restart";
                job.CompletedAt = DateTime.UtcNow;
                job.UpdatedAt = DateTime.UtcNow;
            }

            if (stale.Count > 0)
                await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not recover stale VmMigrationJobs on startup (table may not exist yet before EF migration).");
        }
    }

    private async Task ProcessNextMigrationAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EazyHostDbContext>();

        VmMigrationJob? job;
        try
        {
            job = await db.VmMigrationJobs
                .Include(j => j.SourceNode)
                .Include(j => j.TargetNode)
                .Include(j => j.SourceVirtualMachine)
                .Where(j => j.Status == VmMigrationStatus.Queued)
                .OrderBy(j => j.CreatedAt)
                .FirstOrDefaultAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Table may not exist yet before the user runs the EF Core migration
            _logger.LogDebug(ex, "VmMigrationJobs poll skipped.");
            await Task.Delay(TimeSpan.FromSeconds(15), ct);
            return;
        }

        if (job == null) return;

        var hyperV = scope.ServiceProvider.GetRequiredService<IHyperVService>();
        var proxmox = scope.ServiceProvider.GetRequiredService<IProxmoxService>();
        var migrationService = scope.ServiceProvider.GetRequiredService<IVmMigrationService>();
        var sshRunner = scope.ServiceProvider.GetRequiredService<ProxmoxSshMigrationRunner>();

        var log = new StringBuilder();
        string? exportSessionId = null;
        int? createdProxmoxVmId = null;
        string? currentStagedFile = null;
        Renci.SshNet.SshClient? sshClient = null;

        async Task AppendLogAsync(string message)
        {
            var line = $"[{DateTime.UtcNow:HH:mm:ss}] {message}";
            log.AppendLine(line);
            job.LogOutput = log.Length > MaxLogChars ? log.ToString(log.Length - MaxLogChars, MaxLogChars) : log.ToString();
            job.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(CancellationToken.None);
        }

        async Task UpdateStageAsync(VmMigrationStage stage, string message, int? progressPct = null)
        {
            job.Stage = stage;
            job.StatusMessage = message;
            if (progressPct.HasValue)
                job.ProgressPercent = Math.Clamp(progressPct.Value, 0, 100);
            await AppendLogAsync(message);
        }

        async Task<bool> IsCancelRequestedAsync()
        {
            if (ct.IsCancellationRequested) return true;
            var flag = await db.VmMigrationJobs
                .AsNoTracking()
                .Where(x => x.Id == job.Id)
                .Select(x => x.CancelRequested)
                .FirstOrDefaultAsync(CancellationToken.None);
            job.CancelRequested = flag;
            return flag;
        }

        try
        {
            job.Status = VmMigrationStatus.Running;
            job.StartedAt = DateTime.UtcNow;
            job.ErrorMessage = null;
            await UpdateStageAsync(VmMigrationStage.InspectingSource, $"Inspecting Hyper-V VM '{job.SourceVmName}' on {job.SourceNode.Name}...", 2);

            var inspection = await hyperV.InspectVmAsync(job.SourceNode, job.SourceExternalVmId, ct);
            job.SourceVmName = inspection.Name;
            job.SourceGeneration = inspection.Generation;
            job.ResolvedCpuCores = job.OverrideCpuCores ?? Math.Max(1, inspection.CpuCores);
            job.ResolvedMemoryMb = job.OverrideMemoryMb ?? Math.Max(512, inspection.MemoryMb);
            job.SourceSecureBoot = inspection.SecureBootEnabled;
            job.SourceTpmEnabled = inspection.TpmEnabled;
            job.TotalDiskCount = inspection.Disks.Count;
            job.TotalBytes = inspection.TotalFileSizeBytes;
            if (!job.TargetVlanTag.HasValue && inspection.Nics.FirstOrDefault()?.VlanId is > 0 and <= 4094)
                job.TargetVlanTag = inspection.Nics.First().VlanId;

            await AppendLogAsync(
                $"Detected Gen {inspection.Generation}, {job.ResolvedCpuCores} vCPU, {job.ResolvedMemoryMb} MB RAM, " +
                $"{inspection.Disks.Count} disk(s), {FormatBytes(inspection.TotalFileSizeBytes)} total, " +
                $"SecureBoot={inspection.SecureBootEnabled}, TPM={inspection.TpmEnabled}, Checkpoints={inspection.CheckpointCount}.");

            if (inspection.Disks.Count == 0)
                throw new InvalidOperationException($"Hyper-V VM '{inspection.Name}' has no attached virtual hard disks.");

            if (await IsCancelRequestedAsync())
                throw new OperationCanceledException("Migration cancelled by user.");

            // Cold Copy: gracefully shut down source VM if not Off
            if (!string.Equals(inspection.State, "Off", StringComparison.OrdinalIgnoreCase))
            {
                await UpdateStageAsync(VmMigrationStage.ShuttingDownSource, $"Source VM is '{inspection.State}'. Sending graceful shutdown...", 5);
                await hyperV.PowerActionAsync(job.SourceNode, job.SourceExternalVmId, VmPowerAction.Shutdown, ct);
                await WaitForHyperVVmOffAsync(hyperV, job.SourceNode, job.SourceExternalVmId, IsCancelRequestedAsync, ct);
                await AppendLogAsync("Source Hyper-V VM is now Off.");
                inspection = await hyperV.InspectVmAsync(job.SourceNode, job.SourceExternalVmId, ct);
            }

            if (await IsCancelRequestedAsync())
                throw new OperationCanceledException("Migration cancelled by user.");

            // Create export session (flattens .avhdx checkpoints automatically if detected)
            if (inspection.HasDifferencingDisks)
                await UpdateStageAsync(VmMigrationStage.FlatteningDisks, "Differencing checkpoint disk(s) detected. Flattening via Convert-VHD on Hyper-V host...", 10);
            else
                await UpdateStageAsync(VmMigrationStage.InspectingSource, "Opening direct HTTP streaming export session on Hyper-V Agent...", 10);

            var exportSession = await hyperV.CreateExportSessionAsync(
                job.SourceNode,
                job.SourceExternalVmId,
                new HyperVExportSessionRequest { AllowFlattenDifferencing = true },
                ct);

            exportSessionId = exportSession.SessionId;
            job.ExportSessionId = exportSessionId;
            job.TotalDiskCount = exportSession.Disks.Count;
            job.TotalBytes = exportSession.Disks.Sum(d => d.FileSizeBytes);
            await AppendLogAsync($"Export session '{exportSessionId}' ready with {exportSession.Disks.Count} disk(s) ({FormatBytes(job.TotalBytes)}).");

            if (await IsCancelRequestedAsync())
                throw new OperationCanceledException("Migration cancelled by user.");

            // Connect SSH to target Proxmox host & check staging space
            await UpdateStageAsync(VmMigrationStage.CheckingTargetSpace, $"Connecting via SSH to Proxmox host '{job.TargetNode.Name}' and checking staging space at '{job.StagingPath}'...", 14);
            var sshInfo = migrationService.ResolveProxmoxSshCredentials(job.TargetNode);
            sshClient = sshRunner.CreateClient(sshInfo);
            await sshClient.ConnectAsync(ct);

            var largestDiskBytes = exportSession.Disks.Max(d => d.FileSizeBytes);
            var requiredFree = largestDiskBytes + (1L * 1024 * 1024 * 1024);
            var freeBytes = await sshRunner.EnsureStagingDirectoryAndGetFreeBytesAsync(sshClient, job.StagingPath, ct);
            await AppendLogAsync($"Proxmox staging directory '{job.StagingPath}' has {FormatBytes(freeBytes)} free (largest disk requires ~{FormatBytes(requiredFree)}).");

            if (freeBytes < requiredFree)
            {
                throw new IOException(
                    $"Insufficient free space on Proxmox staging path '{job.StagingPath}'. " +
                    $"Free: {FormatBytes(freeBytes)}, needed for largest disk + buffer: {FormatBytes(requiredFree)}.");
            }

            // Allocate next VMID and create Proxmox VM shell
            var newVmId = await proxmox.GetNextAvailableVmIdAsync(job.TargetNode, ct);
            job.TargetProxmoxVmId = newVmId;
            await AppendLogAsync($"Allocated Proxmox VMID {newVmId} on node '{job.TargetNode.NodeName}'. Creating VM shell ({job.GuestProfile}, Gen {job.SourceGeneration})...");

            await sshRunner.CreateTargetVmShellAsync(sshClient, newVmId, job, inspection, ct);
            createdProxmoxVmId = newVmId;
            await AppendLogAsync($"Created Proxmox VM {newVmId} ('{job.TargetVmName}').");

            // Transfer & import each disk sequentially (keeps staging disk usage bounded to 1 disk at a time)
            long completedDiskBytes = 0;
            var totalDisks = exportSession.Disks.Count;
            var totalAllBytes = Math.Max(1L, job.TotalBytes);

            for (var i = 0; i < totalDisks; i++)
            {
                if (await IsCancelRequestedAsync())
                    throw new OperationCanceledException("Migration cancelled by user.");

                var disk = exportSession.Disks[i];
                job.CurrentDiskIndex = i + 1;
                var ext = Path.GetExtension(disk.FileName);
                if (string.IsNullOrWhiteSpace(ext)) ext = ".vhdx";
                var stagedFile = $"{job.StagingPath}/eazyhost-{job.Id:N}-disk{i}{ext}";
                currentStagedFile = stagedFile;

                var downloadUrl = hyperV.BuildExportDiskUrl(job.SourceNode, disk.Token);
                await UpdateStageAsync(
                    VmMigrationStage.TransferringDisks,
                    $"Transferring disk {i + 1}/{totalDisks} ({disk.FileName}, {FormatBytes(disk.FileSizeBytes)}) to Proxmox...",
                    ComputeOverallPercent(i, totalDisks, 0.0));

                await sshRunner.DownloadDiskFromHyperVAsync(
                    sshClient,
                    downloadUrl,
                    job.SourceNode.ApiTokenSecret,
                    job.SourceNode.IgnoreSslErrors,
                    stagedFile,
                    disk.FileSizeBytes,
                    async (diskBytesSoFar, mbps) =>
                    {
                        var diskFrac = disk.FileSizeBytes > 0 ? Math.Clamp(diskBytesSoFar / (double)disk.FileSizeBytes, 0, 1) : 0;
                        job.BytesTransferred = Math.Min(totalAllBytes, completedDiskBytes + diskBytesSoFar);
                        job.TransferRateMbps = mbps;
                        job.ProgressPercent = ComputeOverallPercent(i, totalDisks, diskFrac * 0.65);
                        job.StatusMessage = $"Transferring disk {i + 1}/{totalDisks}: {FormatBytes(diskBytesSoFar)} / {FormatBytes(disk.FileSizeBytes)} ({mbps:F1} MB/s)";
                        job.UpdatedAt = DateTime.UtcNow;
                        await db.SaveChangesAsync(CancellationToken.None);
                    },
                    IsCancelRequestedAsync,
                    ct);

                completedDiskBytes += disk.FileSizeBytes;
                job.BytesTransferred = Math.Min(totalAllBytes, completedDiskBytes);
                job.TransferRateMbps = 0;

                await UpdateStageAsync(
                    VmMigrationStage.ImportingDisks,
                    $"Converting & importing disk {i + 1}/{totalDisks} into Proxmox storage '{job.TargetStorage}'...",
                    ComputeOverallPercent(i, totalDisks, 0.65));

                var attachedSlot = await sshRunner.ImportAndAttachDiskAsync(
                    sshClient,
                    newVmId,
                    i,
                    stagedFile,
                    job.TargetStorage,
                    job.GuestProfile,
                    async importPct =>
                    {
                        job.ProgressPercent = ComputeOverallPercent(i, totalDisks, 0.65 + (importPct / 100.0) * 0.35);
                        job.StatusMessage = $"Importing disk {i + 1}/{totalDisks} into '{job.TargetStorage}': {importPct}%";
                        job.UpdatedAt = DateTime.UtcNow;
                        await db.SaveChangesAsync(CancellationToken.None);
                    },
                    IsCancelRequestedAsync,
                    ct);

                await AppendLogAsync($"Disk {i + 1}/{totalDisks} imported and attached as '{attachedSlot}'. Cleaning up staged file...");
                await sshRunner.DeleteFileAsync(sshClient, stagedFile);
                currentStagedFile = null;
            }

            // Create EazyHost VirtualMachine record for the copied Proxmox VM
            await UpdateStageAsync(VmMigrationStage.ConfiguringTargetVm, "Registering new Proxmox VM in EazyHost database...", 96);
            var createdVm = await RegisterCopiedVmAsync(db, job, ct);
            job.TargetVirtualMachineId = createdVm.Id;

            if (job.AutoStartTarget)
            {
                await UpdateStageAsync(VmMigrationStage.StartingTargetVm, $"Starting Proxmox VM {newVmId}...", 98);
                var startUpid = await proxmox.PowerActionAsync(job.TargetNode, newVmId, VmPowerAction.Start, ct);
                if (!string.IsNullOrWhiteSpace(startUpid))
                    await proxmox.WaitForTaskAsync(job.TargetNode, startUpid, ct);
                createdVm.Status = VmStatus.Running;
                createdVm.UpdatedAt = DateTime.UtcNow;
            }

            // Mark success before finally cleanup so partial-VM cleanup doesn't delete it
            createdProxmoxVmId = null;

            job.Status = VmMigrationStatus.Completed;
            job.Stage = VmMigrationStage.Completed;
            job.ProgressPercent = 100;
            job.TransferRateMbps = 0;
            job.CompletedAt = DateTime.UtcNow;
            await UpdateStageAsync(
                VmMigrationStage.Completed,
                $"Copy completed! Proxmox VM #{newVmId} ('{job.TargetVmName}') is ready on {job.TargetNode.NodeName}.",
                100);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            job.Status = VmMigrationStatus.Cancelled;
            job.Stage = VmMigrationStage.Cancelled;
            job.TransferRateMbps = 0;
            job.ErrorMessage = "Cancelled by user.";
            job.CompletedAt = DateTime.UtcNow;
            await UpdateStageAsync(VmMigrationStage.Cancelled, "Migration cancelled by user. Partial target resources cleaned up.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VmMigrationJob {JobId} failed for Hyper-V VM {SourceVm}", job.Id, job.SourceVmName);
            job.Status = VmMigrationStatus.Failed;
            job.Stage = VmMigrationStage.Failed;
            job.TransferRateMbps = 0;
            job.ErrorMessage = ex.Message.Length > 1950 ? ex.Message[..1950] : ex.Message;
            job.CompletedAt = DateTime.UtcNow;
            await UpdateStageAsync(VmMigrationStage.Failed, $"Migration failed: {ex.Message}");
        }
        finally
        {
            if (sshClient != null)
            {
                try
                {
                    if (!sshClient.IsConnected) sshClient.Connect();
                    if (!string.IsNullOrWhiteSpace(currentStagedFile))
                        await sshRunner.DeleteFileAsync(sshClient, currentStagedFile);
                    if (createdProxmoxVmId.HasValue)
                        await sshRunner.DestroyPartialVmAsync(sshClient, createdProxmoxVmId.Value);
                    sshClient.Disconnect();
                }
                catch { }
                sshClient.Dispose();
            }

            if (!string.IsNullOrWhiteSpace(exportSessionId))
            {
                try
                {
                    await hyperV.CloseExportSessionAsync(job.SourceNode, exportSessionId, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to close Hyper-V export session {SessionId}", exportSessionId);
                }
            }
        }
    }

    private static async Task WaitForHyperVVmOffAsync(
        IHyperVService hyperV,
        ProxmoxNode sourceNode,
        string externalVmId,
        Func<Task<bool>> isCancelRequested,
        CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddMinutes(3);
        while (DateTime.UtcNow < deadline)
        {
            if (await isCancelRequested())
                throw new OperationCanceledException("Cancelled while waiting for Hyper-V VM to shut down.");

            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            var stats = await hyperV.InspectVmAsync(sourceNode, externalVmId, ct);
            if (string.Equals(stats.State, "Off", StringComparison.OrdinalIgnoreCase))
                return;
        }

        throw new TimeoutException(
            "Timed out after 3 minutes waiting for the Hyper-V VM to shut down gracefully. " +
            "Shut it down manually in Hyper-V (or EazyHost) and click Retry.");
    }

    private static async Task<VirtualMachine> RegisterCopiedVmAsync(EazyHostDbContext db, VmMigrationJob job, CancellationToken ct)
    {
        var plans = await db.VmPlans.OrderBy(p => p.CpuCores).ThenBy(p => p.MemoryMb).ToListAsync(ct);
        var matchedPlan = plans.FirstOrDefault(p => p.CpuCores >= job.ResolvedCpuCores && p.MemoryMb >= job.ResolvedMemoryMb)
            ?? plans.LastOrDefault()
            ?? throw new InvalidOperationException("No VM Profile (VmPlan) exists in EazyHost to attach to the copied VM.");

        var targetClusterId = job.TargetNode.ProxmoxClusterId;
        var defaultTemplate = await db.OsTemplates
            .Where(t => targetClusterId == null || t.ProxmoxClusterId == targetClusterId)
            .OrderBy(t => t.SortOrder)
            .FirstOrDefaultAsync(ct)
            ?? await db.OsTemplates.OrderBy(t => t.SortOrder).FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("No OS Template exists in EazyHost to attach to the copied VM.");

        var ownerUserId = job.SourceVirtualMachine?.UserId
            ?? job.TriggeredByUserId
            ?? await db.Users.Select(u => u.Id).FirstAsync(ct);

        var vm = new VirtualMachine
        {
            UserId = ownerUserId,
            ProjectId = job.ProjectId ?? job.SourceVirtualMachine?.ProjectId,
            ProxmoxNodeId = job.TargetNodeId,
            VmPlanId = matchedPlan.Id,
            OsTemplateId = defaultTemplate.Id,
            ProxmoxVmId = job.TargetProxmoxVmId,
            Hostname = job.TargetVmName,
            Status = VmStatus.Stopped,
            RootUsername = job.GuestProfile == VmMigrationGuestProfile.WindowsSafe ? "Administrator" : "root",
            IsImported = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        db.VirtualMachines.Add(vm);
        await db.SaveChangesAsync(ct);
        return vm;
    }

    private static int ComputeOverallPercent(int diskIndex, int totalDisks, double diskFraction)
    {
        // 15%..95% (80% span) is allocated across all disks
        var perDisk = 80.0 / Math.Max(1, totalDisks);
        return Math.Clamp((int)Math.Round(15.0 + (diskIndex * perDisk) + (diskFraction * perDisk)), 15, 95);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double val = bytes;
        var idx = 0;
        while (val >= 1024 && idx < units.Length - 1)
        {
            val /= 1024;
            idx++;
        }
        return $"{val:F1} {units[idx]}";
    }
}
