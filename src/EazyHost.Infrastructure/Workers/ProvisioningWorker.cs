using System.Text.Json;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EazyHost.Infrastructure.Workers;

public class ProvisioningWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ProvisioningWorker> _logger;

    public ProvisioningWorker(IServiceScopeFactory scopeFactory, ILogger<ProvisioningWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("EazyHost ProvisioningWorker started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessNextJobAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error in ProvisioningWorker loop.");
            }

            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }

    private async Task ProcessNextJobAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EazyHostDbContext>();
        var proxmox = scope.ServiceProvider.GetRequiredService<IProxmoxService>();
        var hyperV = scope.ServiceProvider.GetRequiredService<IHyperVService>();
        var ipam = scope.ServiceProvider.GetRequiredService<IIpamService>();
        var vmScripts = scope.ServiceProvider.GetRequiredService<IVmScriptService>();

        var job = await db.ProvisioningJobs
            .Include(j => j.VirtualMachine).ThenInclude(v => v.ProxmoxNode)
            .Include(j => j.VirtualMachine).ThenInclude(v => v.VmPlan)
            .Include(j => j.VirtualMachine).ThenInclude(v => v.OsTemplate)
            .Include(j => j.VirtualMachine).ThenInclude(v => v.AssignedIp)
            .Where(j => j.Status == ProvisioningJobStatus.Queued)
            .OrderBy(j => j.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (job == null) return;

        job.Status = ProvisioningJobStatus.Running;
        job.StartedAt = DateTime.UtcNow;
        job.Attempts++;
        await db.SaveChangesAsync(ct);

        var vm = job.VirtualMachine;
        var payload = string.IsNullOrWhiteSpace(job.PayloadJson)
            ? new ProvisioningPayload()
            : JsonSerializer.Deserialize<ProvisioningPayload>(job.PayloadJson) ?? new ProvisioningPayload();

        try
        {
            switch (job.JobType)
            {
                case ProvisioningJobType.Provision:
                    await RunProvisionAsync(db, proxmox, hyperV, job, vm, payload, ct);
                    if (payload.PostInstallScripts is { Count: > 0 } && !string.IsNullOrWhiteSpace(payload.RootPassword))
                    {
                        await vmScripts.QueueDeployExecutionsAsync(
                            vm,
                            payload.TriggeredByUserId ?? vm.UserId,
                            payload.RootPassword,
                            payload.PostInstallScripts,
                            ct);
                    }
                    break;
                case ProvisioningJobType.Rebuild:
                    await RunRebuildAsync(db, proxmox, hyperV, job, vm, payload, ct);
                    break;
                case ProvisioningJobType.Delete:
                    await RunDeleteAsync(db, proxmox, hyperV, ipam, job, vm, ct);
                    break;
            }

            job.Status = ProvisioningJobStatus.Completed;
            job.CompletedAt = DateTime.UtcNow;
            job.ErrorMessage = null;
            // Clear sensitive password from payload after completion
            job.PayloadJson = null;
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ProvisioningJob {JobId} ({Type}) failed for VM {VmId}", job.Id, job.JobType, vm.Id);
            job.Status = ProvisioningJobStatus.Failed;
            job.ErrorMessage = ex.Message;
            job.CompletedAt = DateTime.UtcNow;
            vm.Status = VmStatus.Error;
            vm.LastError = ex.Message;
            vm.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task RunProvisionAsync(
        EazyHostDbContext db,
        IProxmoxService proxmox,
        IHyperVService hyperV,
        ProvisioningJob job,
        VirtualMachine vm,
        ProvisioningPayload payload,
        CancellationToken ct)
    {
        vm.Status = VmStatus.Provisioning;
        vm.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        var ipCidr = vm.AssignedIp != null
            ? $"{vm.AssignedIp.Address}/{vm.AssignedIp.CidrPrefix}"
            : "dhcp";
        var gateway = vm.AssignedIp?.Gateway ?? string.Empty;

        if (vm.ProxmoxNode.HypervisorType == HypervisorType.HyperV)
        {
            var res = await hyperV.ProvisionVmAsync(vm.ProxmoxNode, new HyperVProvisionRequest
            {
                Hostname = vm.Hostname,
                TemplateVhdxPath = vm.OsTemplate.TemplatePath ?? string.Empty,
                StorageRootPath = vm.ProxmoxNode.StoragePool,
                SwitchName = vm.ProxmoxNode.BridgeName,
                CpuCores = vm.VmPlan.CpuCores,
                MemoryMb = vm.VmPlan.MemoryMb,
                DiskGb = vm.VmPlan.DiskGb,
                IpCidr = ipCidr,
                Gateway = gateway,
                RootUsername = vm.RootUsername,
                RootPassword = payload.RootPassword,
                SshPublicKey = payload.SshPublicKey
            }, ct);

            vm.ExternalVmId = res.VmGuid;
            job.ProxmoxUpid = $"hyperv:{res.VmGuid}";
            vm.Status = VmStatus.Running;
            vm.LastError = null;
            vm.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return;
        }

        var newVmId = await proxmox.GetNextAvailableVmIdAsync(vm.ProxmoxNode, ct);
        vm.ProxmoxVmId = newVmId;
        await db.SaveChangesAsync(ct);

        var cloneUpid = await proxmox.CloneTemplateAsync(vm.ProxmoxNode, vm.OsTemplate.ProxmoxTemplateVmId, newVmId, vm.Hostname, ct);
        job.ProxmoxUpid = cloneUpid;
        await db.SaveChangesAsync(ct);
        await proxmox.WaitForTaskAsync(vm.ProxmoxNode, cloneUpid, ct);

        await proxmox.ConfigureVmAsync(
            vm.ProxmoxNode,
            newVmId,
            vm.VmPlan.CpuCores,
            vm.VmPlan.MemoryMb,
            ipCidr,
            gateway,
            vm.RootUsername,
            payload.RootPassword,
            payload.SshPublicKey,
            ct);

        await proxmox.ResizeDiskAsync(vm.ProxmoxNode, newVmId, "scsi0", vm.VmPlan.DiskGb, ct);

        var startUpid = await proxmox.PowerActionAsync(vm.ProxmoxNode, newVmId, VmPowerAction.Start, ct);
        await proxmox.WaitForTaskAsync(vm.ProxmoxNode, startUpid, ct);

        vm.Status = VmStatus.Running;
        vm.LastError = null;
        vm.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private static async Task RunRebuildAsync(
        EazyHostDbContext db,
        IProxmoxService proxmox,
        IHyperVService hyperV,
        ProvisioningJob job,
        VirtualMachine vm,
        ProvisioningPayload payload,
        CancellationToken ct)
    {
        if (vm.ProxmoxNode.HypervisorType == HypervisorType.HyperV)
        {
            if (!string.IsNullOrWhiteSpace(vm.ExternalVmId))
            {
                try { await hyperV.DeleteVmAsync(vm.ProxmoxNode, vm.ExternalVmId, ct); } catch { }
            }
            await RunProvisionAsync(db, proxmox, hyperV, job, vm, payload, ct);
            return;
        }

        if (vm.ProxmoxVmId.HasValue)
        {
            try
            {
                var stopUpid = await proxmox.PowerActionAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value, VmPowerAction.Stop, ct);
                await proxmox.WaitForTaskAsync(vm.ProxmoxNode, stopUpid, ct);
            }
            catch
            {
                // VM may already be stopped
            }

            var delUpid = await proxmox.DeleteVmAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value, ct);
            await proxmox.WaitForTaskAsync(vm.ProxmoxNode, delUpid, ct);
        }

        await RunProvisionAsync(db, proxmox, hyperV, job, vm, payload, ct);
    }

    private static async Task RunDeleteAsync(
        EazyHostDbContext db,
        IProxmoxService proxmox,
        IHyperVService hyperV,
        IIpamService ipam,
        ProvisioningJob job,
        VirtualMachine vm,
        CancellationToken ct)
    {
        if (vm.ProxmoxNode.HypervisorType == HypervisorType.HyperV)
        {
            if (!string.IsNullOrWhiteSpace(vm.ExternalVmId))
            {
                try
                {
                    await hyperV.DeleteVmAsync(vm.ProxmoxNode, vm.ExternalVmId, ct);
                }
                catch (Exception ex) when (ex.Message.Contains("404", StringComparison.OrdinalIgnoreCase) ||
                                           ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
                {
                    // Already removed on Hyper-V host
                }
                job.ProxmoxUpid = $"hyperv:delete:{vm.ExternalVmId}";
                await db.SaveChangesAsync(ct);
            }
        }
        else if (vm.ProxmoxVmId.HasValue)
        {
            try
            {
                var stopUpid = await proxmox.PowerActionAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value, VmPowerAction.Stop, ct);
                await proxmox.WaitForTaskAsync(vm.ProxmoxNode, stopUpid, ct);
            }
            catch
            {
                // Ignore if already stopped or never created
            }

            var delUpid = await proxmox.DeleteVmAsync(vm.ProxmoxNode, vm.ProxmoxVmId.Value, ct);
            if (!string.IsNullOrWhiteSpace(delUpid))
            {
                job.ProxmoxUpid = delUpid;
                await db.SaveChangesAsync(ct);
                await proxmox.WaitForTaskAsync(vm.ProxmoxNode, delUpid, ct);
            }
        }

        await ipam.ReleaseIpAsync(vm.Id, ct);

        vm.Status = VmStatus.Deleted;
        vm.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }
}
