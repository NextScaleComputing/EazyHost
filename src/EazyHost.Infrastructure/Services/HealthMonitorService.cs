using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EazyHost.Infrastructure.Services;

public class HealthMonitorService : IHealthMonitorService
{
    private readonly EazyHostDbContext _db;
    private readonly IProxmoxService _proxmox;
    private readonly IHyperVService _hyperV;
    private readonly IProxmoxBackupService _pbs;
    private readonly IDockerHostService _dockerHost;
    private readonly IAlertEvaluationService _evaluator;
    private readonly MonitoringOptions _options;
    private readonly ILogger<HealthMonitorService> _logger;

    public HealthMonitorService(
        EazyHostDbContext db,
        IProxmoxService proxmox,
        IHyperVService hyperV,
        IProxmoxBackupService pbs,
        IDockerHostService dockerHost,
        IAlertEvaluationService evaluator,
        IOptions<MonitoringOptions> options,
        ILogger<HealthMonitorService> logger)
    {
        _db = db;
        _proxmox = proxmox;
        _hyperV = hyperV;
        _pbs = pbs;
        _dockerHost = dockerHost;
        _evaluator = evaluator;
        _options = options.Value;
        _logger = logger;
    }

    public async Task PollAllAsync(CancellationToken ct = default)
    {
        var nodes = await _db.ProxmoxNodes
            .Where(n => n.IsActive)
            .OrderBy(n => n.Name)
            .ToListAsync(ct);

        var now = DateTime.UtcNow;

        foreach (var node in nodes)
        {
            ct.ThrowIfCancellationRequested();
            await PollSingleNodeAsync(node, now, ct);
        }

        await PruneOldSnapshotsAsync(Math.Max(1, _options.SnapshotRetentionDays), ct);
    }

    private async Task PollSingleNodeAsync(ProxmoxNode node, DateTime now, CancellationToken ct)
    {
        ProxmoxNodeStatus status;
        try
        {
            status = node.HypervisorType switch
            {
                HypervisorType.Proxmox => await _proxmox.TestConnectionAsync(node, ct),
                HypervisorType.HyperV => await _hyperV.TestConnectionAsync(node, ct),
                HypervisorType.ProxmoxBackupServer => await _pbs.TestConnectionAsync(node, ct),
                HypervisorType.DockerHost => await _dockerHost.TestConnectionAsync(node, ct),
                _ => new ProxmoxNodeStatus { IsOnline = false, ErrorMessage = $"Unsupported hypervisor type: {node.HypervisorType}" }
            };
        }
        catch (Exception ex)
        {
            status = new ProxmoxNodeStatus { IsOnline = false, ErrorMessage = ex.Message };
        }

        var prevOnline = node.LastKnownOnline;
        var cpuPct = status.IsOnline ? Math.Round(Math.Clamp(status.CpuUsagePercent, 0, 100), 1) : 0;
        var memPct = status.IsOnline ? AlertEvaluationService.ComputeMemoryUsagePercent(status) : 0;
        var storagePct = status.IsOnline ? AlertEvaluationService.ComputeStorageUsagePercent(status) : null;

        node.LastKnownOnline = status.IsOnline;
        node.LastHealthCheckUtc = now;
        node.LastCpuUsagePercent = status.IsOnline ? cpuPct : null;
        node.LastMemoryUsagePercent = status.IsOnline && status.MemoryTotalBytes > 0 ? memPct : null;
        node.LastStorageUsagePercent = storagePct;
        node.LastHealthError = status.IsOnline ? null : Truncate(status.ErrorMessage, 950);
        node.ConsecutiveHealthFailures = status.IsOnline ? 0 : node.ConsecutiveHealthFailures + 1;

        var shouldRecordSnapshot = await ShouldRecordSnapshotAsync(node.Id, prevOnline, status.IsOnline, now, ct);
        if (shouldRecordSnapshot)
        {
            var (storageUsed, storageTotal) = ExtractStorageBytes(status);
            _db.NodeHealthSnapshots.Add(new NodeHealthSnapshot
            {
                ProxmoxNodeId = node.Id,
                IsOnline = status.IsOnline,
                CpuUsagePercent = cpuPct,
                MemoryUsagePercent = memPct,
                MemoryUsedBytes = status.MemoryUsedBytes,
                MemoryTotalBytes = status.MemoryTotalBytes,
                StorageUsagePercent = storagePct ?? 0,
                StorageUsedBytes = storageUsed,
                StorageTotalBytes = storageTotal,
                UptimeSeconds = status.UptimeSeconds,
                ErrorMessage = status.IsOnline ? null : Truncate(status.ErrorMessage, 950),
                RecordedAtUtc = now
            });
        }

        await _db.SaveChangesAsync(ct);

        var nodeMuted = node.AlertsMutedUntilUtc.HasValue && node.AlertsMutedUntilUtc.Value > now;
        await _evaluator.EvaluateNodeHealthAsync(node, status, nodeMuted, ct);

        if (_options.VmStatusSyncEnabled && status.IsOnline &&
            (node.HypervisorType == HypervisorType.Proxmox || node.HypervisorType == HypervisorType.HyperV))
        {
            await SyncNodeVmsAsync(node, nodeMuted, now, ct);
        }
    }

    private async Task SyncNodeVmsAsync(ProxmoxNode node, bool nodeMuted, DateTime now, CancellationToken ct)
    {
        List<ProxmoxClusterVmInfo> liveVms;
        try
        {
            liveVms = node.HypervisorType == HypervisorType.Proxmox
                ? await _proxmox.ListClusterVmsAsync(node, ct)
                : await _hyperV.ListClusterVmsAsync(node, ct);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Skipping VM status sync for node {Node}: unable to list cluster VMs.", node.Name);
            return;
        }

        var managedVms = await _db.VirtualMachines
            .Where(v => v.ProxmoxNodeId == node.Id &&
                        (v.Status == VmStatus.Running || v.Status == VmStatus.Stopped))
            .ToListAsync(ct);

        if (managedVms.Count == 0) return;

        var vmIds = managedVms.Select(v => v.Id).ToList();
        var busyProvisioningIds = await _db.ProvisioningJobs
            .Where(j => vmIds.Contains(j.VirtualMachineId) &&
                        (j.Status == ProvisioningJobStatus.Queued || j.Status == ProvisioningJobStatus.Running))
            .Select(j => j.VirtualMachineId)
            .Distinct()
            .ToListAsync(ct);

        var busyMigrationIds = await _db.VmMigrationJobs
            .Where(j => j.SourceVirtualMachineId.HasValue &&
                        vmIds.Contains(j.SourceVirtualMachineId.Value) &&
                        (j.Status == VmMigrationStatus.Queued || j.Status == VmMigrationStatus.Running))
            .Select(j => j.SourceVirtualMachineId!.Value)
            .Distinct()
            .ToListAsync(ct);

        var busySet = new HashSet<Guid>(busyProvisioningIds.Concat(busyMigrationIds));

        var liveByProxmoxId = liveVms
            .Where(v => v.VmId > 0 && !v.IsTemplate)
            .GroupBy(v => v.VmId)
            .ToDictionary(g => g.Key, g => g.First());

        var liveByExternalId = liveVms
            .Where(v => !string.IsNullOrWhiteSpace(v.ExternalVmId) && !v.IsTemplate)
            .GroupBy(v => v.ExternalVmId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var vm in managedVms)
        {
            if (busySet.Contains(vm.Id)) continue;

            ProxmoxClusterVmInfo? live = null;
            if (node.HypervisorType == HypervisorType.Proxmox && vm.ProxmoxVmId.HasValue)
                liveByProxmoxId.TryGetValue(vm.ProxmoxVmId.Value, out live);
            else if (node.HypervisorType == HypervisorType.HyperV && !string.IsNullOrWhiteSpace(vm.ExternalVmId))
                liveByExternalId.TryGetValue(vm.ExternalVmId, out live);

            if (live == null) continue;

            var isRunning = string.Equals(live.Status, "running", StringComparison.OrdinalIgnoreCase);
            var vmMuted = nodeMuted || (vm.AlertsMutedUntilUtc.HasValue && vm.AlertsMutedUntilUtc.Value > now);

            vm.LastStatusSyncUtc = now;
            await _evaluator.EvaluateVmUnexpectedStopAsync(vm, isRunning, vmMuted, ct);

            // If VM came back running on hypervisor after being Stopped, sync status back to Running
            if (isRunning && vm.Status == VmStatus.Stopped)
            {
                vm.Status = VmStatus.Running;
                vm.LastError = null;
                vm.UpdatedAt = now;
            }
        }

        await _db.SaveChangesAsync(ct);
    }

    private async Task<bool> ShouldRecordSnapshotAsync(Guid nodeId, bool? prevOnline, bool currentOnline, DateTime now, CancellationToken ct)
    {
        if (prevOnline.HasValue && prevOnline.Value != currentOnline)
            return true;

        var lastRecorded = await _db.NodeHealthSnapshots
            .Where(s => s.ProxmoxNodeId == nodeId)
            .OrderByDescending(s => s.RecordedAtUtc)
            .Select(s => (DateTime?)s.RecordedAtUtc)
            .FirstOrDefaultAsync(ct);

        if (!lastRecorded.HasValue)
            return true;

        return (now - lastRecorded.Value).TotalMinutes >= Math.Max(1, _options.SnapshotIntervalMinutes);
    }

    public async Task<MonitoringOverviewDto> GetOverviewAsync(CancellationToken ct = default)
    {
        var nodes = await GetNodeHealthSummariesAsync(24, ct);
        var activeIncidents = await _db.AlertIncidents
            .Where(i => i.Status != AlertIncidentStatus.Resolved)
            .OrderByDescending(i => i.Severity)
            .ThenByDescending(i => i.OpenedAtUtc)
            .Take(20)
            .ToListAsync(ct);

        return new MonitoringOverviewDto
        {
            TotalActiveNodes = nodes.Count,
            OnlineNodes = nodes.Count(n => n.IsOnline == true),
            OfflineNodes = nodes.Count(n => n.IsOnline == false),
            UnknownNodes = nodes.Count(n => !n.IsOnline.HasValue),
            OpenIncidents = activeIncidents.Count(i => i.Status == AlertIncidentStatus.Open),
            AcknowledgedIncidents = activeIncidents.Count(i => i.Status == AlertIncidentStatus.Acknowledged),
            CriticalIncidents = activeIncidents.Count(i => i.Severity == AlertSeverity.Critical),
            Nodes = nodes,
            RecentIncidents = activeIncidents.Select(ToDto).ToList()
        };
    }

    public async Task<List<NodeHealthSummaryDto>> GetNodeHealthSummariesAsync(int sparklineHours = 24, CancellationToken ct = default)
    {
        var nodes = await _db.ProxmoxNodes
            .Include(n => n.ProxmoxCluster)
            .Where(n => n.IsActive)
            .OrderBy(n => n.Name)
            .ToListAsync(ct);

        var cutoff = DateTime.UtcNow.AddHours(-Math.Clamp(sparklineHours, 1, 168));
        var nodeIds = nodes.Select(n => n.Id).ToList();

        var snapshots = await _db.NodeHealthSnapshots
            .Where(s => nodeIds.Contains(s.ProxmoxNodeId) && s.RecordedAtUtc >= cutoff)
            .OrderBy(s => s.RecordedAtUtc)
            .ToListAsync(ct);

        var snapshotsByNode = snapshots
            .GroupBy(s => s.ProxmoxNodeId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var activeCountsByNode = await _db.AlertIncidents
            .Where(i => i.TargetType == AlertTargetType.Node && i.Status != AlertIncidentStatus.Resolved)
            .GroupBy(i => i.TargetId)
            .Select(g => new { NodeId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.NodeId, x => x.Count, ct);

        return nodes.Select(n =>
        {
            snapshotsByNode.TryGetValue(n.Id, out var nodeSnaps);
            nodeSnaps ??= new List<NodeHealthSnapshot>();

            double? uptime = null;
            if (nodeSnaps.Count > 0)
            {
                uptime = Math.Round((double)nodeSnaps.Count(s => s.IsOnline) / nodeSnaps.Count * 100.0, 1);
            }

            // Downsample sparkline to at most 24 evenly spaced points for crisp UI rendering
            var sparklinePoints = Downsample(nodeSnaps, 24)
                .Select(s => new NodeSparklinePointDto
                {
                    RecordedAtUtc = s.RecordedAtUtc,
                    IsOnline = s.IsOnline,
                    CpuUsagePercent = s.CpuUsagePercent,
                    MemoryUsagePercent = s.MemoryUsagePercent,
                    StorageUsagePercent = s.StorageUsagePercent
                })
                .ToList();

            return new NodeHealthSummaryDto
            {
                NodeId = n.Id,
                Name = n.Name,
                Host = n.Host,
                HypervisorType = n.HypervisorType,
                ClusterName = n.ProxmoxCluster?.Name,
                IsOnline = n.LastKnownOnline,
                LastHealthCheckUtc = n.LastHealthCheckUtc,
                CpuUsagePercent = n.LastCpuUsagePercent,
                MemoryUsagePercent = n.LastMemoryUsagePercent,
                StorageUsagePercent = n.LastStorageUsagePercent,
                Uptime24hPercent = uptime,
                LastHealthError = n.LastHealthError,
                ConsecutiveHealthFailures = n.ConsecutiveHealthFailures,
                AlertsMutedUntilUtc = n.AlertsMutedUntilUtc,
                ActiveIncidentCount = activeCountsByNode.GetValueOrDefault(n.Id, 0),
                Sparkline = sparklinePoints
            };
        }).ToList();
    }

    public async Task<List<AlertIncidentDto>> GetIncidentsForUserAsync(
        string userId,
        bool isAdmin,
        AlertIncidentStatus? status = null,
        int take = 100,
        CancellationToken ct = default)
    {
        var query = await BuildScopedIncidentsQueryAsync(userId, isAdmin, ct);

        if (status.HasValue)
            query = query.Where(i => i.Status == status.Value);

        var items = await query
            .OrderBy(i => i.Status == AlertIncidentStatus.Resolved ? 1 : 0)
            .ThenByDescending(i => i.Severity)
            .ThenByDescending(i => i.OpenedAtUtc)
            .Take(Math.Clamp(take, 1, 500))
            .ToListAsync(ct);

        return items.Select(ToDto).ToList();
    }

    public async Task<int> GetActiveIncidentCountForUserAsync(string userId, bool isAdmin, CancellationToken ct = default)
    {
        var query = await BuildScopedIncidentsQueryAsync(userId, isAdmin, ct);
        return await query.CountAsync(i => i.Status != AlertIncidentStatus.Resolved, ct);
    }

    public async Task<ServiceResult> AcknowledgeIncidentAsync(Guid incidentId, string actorName, string userId, bool isAdmin, CancellationToken ct = default)
    {
        var incident = await _db.AlertIncidents.FirstOrDefaultAsync(i => i.Id == incidentId, ct);
        if (incident == null) return ServiceResult.Fail("Incident not found.");

        if (!await CanAccessIncidentAsync(incident, userId, isAdmin, ct))
            return ServiceResult.Fail("Access denied.");

        if (incident.Status == AlertIncidentStatus.Resolved)
            return ServiceResult.Fail("Incident is already resolved.");

        incident.Status = AlertIncidentStatus.Acknowledged;
        incident.AcknowledgedAtUtc = DateTime.UtcNow;
        incident.AcknowledgedBy = actorName;
        await _db.SaveChangesAsync(ct);

        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> ResolveIncidentAsync(Guid incidentId, string actorName, string userId, bool isAdmin, CancellationToken ct = default)
    {
        var incident = await _db.AlertIncidents.FirstOrDefaultAsync(i => i.Id == incidentId, ct);
        if (incident == null) return ServiceResult.Fail("Incident not found.");

        if (!await CanAccessIncidentAsync(incident, userId, isAdmin, ct))
            return ServiceResult.Fail("Access denied.");

        if (incident.Status == AlertIncidentStatus.Resolved)
            return ServiceResult.Ok();

        incident.Status = AlertIncidentStatus.Resolved;
        incident.ResolvedAtUtc = DateTime.UtcNow;
        incident.ResolvedBy = actorName;
        await _db.SaveChangesAsync(ct);

        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> SetNodeMuteAsync(Guid nodeId, DateTime? mutedUntilUtc, CancellationToken ct = default)
    {
        var node = await _db.ProxmoxNodes.FirstOrDefaultAsync(n => n.Id == nodeId, ct);
        if (node == null) return ServiceResult.Fail("Node not found.");

        node.AlertsMutedUntilUtc = mutedUntilUtc;
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> SetVmMuteAsync(Guid vmId, DateTime? mutedUntilUtc, string userId, bool isAdmin, CancellationToken ct = default)
    {
        var vm = await _db.VirtualMachines.FirstOrDefaultAsync(v => v.Id == vmId, ct);
        if (vm == null) return ServiceResult.Fail("Virtual machine not found.");

        if (!isAdmin && vm.UserId != userId)
        {
            var canManage = await _db.VirtualMachineShares.AnyAsync(
                s => s.VirtualMachineId == vmId && s.SharedWithUserId == userId && s.Permission != VmSharePermission.Viewer, ct);
            if (!canManage)
                return ServiceResult.Fail("Access denied.");
        }

        vm.AlertsMutedUntilUtc = mutedUntilUtc;
        vm.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<int> PruneOldSnapshotsAsync(int retentionDays, CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(-Math.Max(1, retentionDays));
        var stale = await _db.NodeHealthSnapshots
            .Where(s => s.RecordedAtUtc < cutoff)
            .ToListAsync(ct);

        if (stale.Count == 0) return 0;

        _db.NodeHealthSnapshots.RemoveRange(stale);
        await _db.SaveChangesAsync(ct);
        return stale.Count;
    }

    private async Task<IQueryable<AlertIncident>> BuildScopedIncidentsQueryAsync(string userId, bool isAdmin, CancellationToken ct)
    {
        if (isAdmin)
            return _db.AlertIncidents.AsQueryable();

        var sharedVmIds = await _db.VirtualMachineShares
            .Where(s => s.SharedWithUserId == userId)
            .Select(s => s.VirtualMachineId)
            .ToListAsync(ct);

        return _db.AlertIncidents.Where(i =>
            i.TargetType == AlertTargetType.VirtualMachine &&
            (i.TargetUserId == userId || sharedVmIds.Contains(i.TargetId)));
    }

    private async Task<bool> CanAccessIncidentAsync(AlertIncident incident, string userId, bool isAdmin, CancellationToken ct)
    {
        if (isAdmin) return true;
        if (incident.TargetType != AlertTargetType.VirtualMachine) return false;
        if (incident.TargetUserId == userId) return true;

        return await _db.VirtualMachineShares.AnyAsync(
            s => s.VirtualMachineId == incident.TargetId && s.SharedWithUserId == userId, ct);
    }

    private static (long Used, long Total) ExtractStorageBytes(ProxmoxNodeStatus status)
    {
        if (status.Storages != null && status.Storages.Count > 0)
        {
            var top = status.Storages
                .Where(s => s.Active && s.TotalBytes > 0)
                .OrderByDescending(s => (double)s.UsedBytes / s.TotalBytes)
                .FirstOrDefault();

            if (top != null)
                return (top.UsedBytes, top.TotalBytes);
        }

        return (status.RootFsUsedBytes, status.RootFsTotalBytes);
    }

    private static List<NodeHealthSnapshot> Downsample(List<NodeHealthSnapshot> list, int maxPoints)
    {
        if (list.Count <= maxPoints) return list;

        var result = new List<NodeHealthSnapshot>(maxPoints);
        var step = (double)(list.Count - 1) / (maxPoints - 1);
        for (var i = 0; i < maxPoints; i++)
        {
            var idx = (int)Math.Round(i * step);
            result.Add(list[Math.Clamp(idx, 0, list.Count - 1)]);
        }
        return result;
    }

    private static AlertIncidentDto ToDto(AlertIncident i) => new()
    {
        Id = i.Id,
        AlertRuleId = i.AlertRuleId,
        RuleType = i.RuleType,
        Severity = i.Severity,
        Status = i.Status,
        TargetType = i.TargetType,
        TargetId = i.TargetId,
        TargetName = i.TargetName,
        Title = i.Title,
        Message = i.Message,
        CurrentValue = i.CurrentValue,
        ThresholdValue = i.ThresholdValue,
        OpenedAtUtc = i.OpenedAtUtc,
        LastSeenAtUtc = i.LastSeenAtUtc,
        AcknowledgedAtUtc = i.AcknowledgedAtUtc,
        AcknowledgedBy = i.AcknowledgedBy,
        ResolvedAtUtc = i.ResolvedAtUtc,
        ResolvedBy = i.ResolvedBy
    };

    private static string? Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrEmpty(value)) return value;
        return value.Length <= maxLen ? value : value[..maxLen];
    }
}
