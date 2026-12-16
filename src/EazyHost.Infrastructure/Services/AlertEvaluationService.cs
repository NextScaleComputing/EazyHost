using System.Collections.Concurrent;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Infrastructure.Services;

public sealed class MonitoringStreakTracker
{
    private readonly ConcurrentDictionary<string, int> _streaks = new(StringComparer.Ordinal);

    public int Increment(string key) => _streaks.AddOrUpdate(key, 1, (_, current) => current + 1);

    public void Reset(string key) => _streaks.TryRemove(key, out _);

    public int Get(string key) => _streaks.TryGetValue(key, out var val) ? val : 0;
}

public class AlertEvaluationService : IAlertEvaluationService
{
    private readonly EazyHostDbContext _db;
    private readonly IAlertNotificationService _notifications;
    private readonly MonitoringStreakTracker _streaks;

    public AlertEvaluationService(
        EazyHostDbContext db,
        IAlertNotificationService notifications,
        MonitoringStreakTracker streaks)
    {
        _db = db;
        _notifications = notifications;
        _streaks = streaks;
    }

    public async Task EvaluateNodeHealthAsync(ProxmoxNode node, ProxmoxNodeStatus status, bool isMuted, CancellationToken ct = default)
    {
        var rules = await _db.AlertRules
            .Where(r => r.IsEnabled &&
                        (r.RuleType == AlertRuleType.NodeOffline ||
                         r.RuleType == AlertRuleType.NodeCpuHigh ||
                         r.RuleType == AlertRuleType.NodeMemoryHigh ||
                         r.RuleType == AlertRuleType.NodeStorageHigh))
            .ToListAsync(ct);

        var offlineRule = rules.FirstOrDefault(r => r.RuleType == AlertRuleType.NodeOffline);
        if (offlineRule != null)
        {
            var dedupKey = BuildNodeKey(node.Id, AlertRuleType.NodeOffline);
            if (!status.IsOnline)
            {
                var count = _streaks.Increment(dedupKey);
                if (count >= Math.Max(1, offlineRule.ConsecutiveFailuresRequired) && !isMuted)
                {
                    var msg = string.IsNullOrWhiteSpace(status.ErrorMessage)
                        ? $"Node '{node.Name}' ({node.Host}) is unreachable after {count} consecutive checks."
                        : $"Node '{node.Name}' ({node.Host}) is unreachable: {status.ErrorMessage}";

                    await OpenOrTouchIncidentAsync(
                        offlineRule,
                        AlertTargetType.Node,
                        node.Id,
                        node.Name,
                        targetUserId: null,
                        dedupKey,
                        title: $"Node Offline: {node.Name}",
                        message: msg,
                        currentValue: null,
                        thresholdValue: null,
                        ct);
                }
            }
            else
            {
                _streaks.Reset(dedupKey);
                await AutoResolveIncidentAsync(dedupKey, "System (Recovered)", ct);
            }
        }

        if (!status.IsOnline)
        {
            // Do not evaluate resource thresholds while node is offline
            return;
        }

        var cpuPct = Math.Round(Math.Clamp(status.CpuUsagePercent, 0, 100), 1);
        var memPct = ComputeMemoryUsagePercent(status);
        var storagePct = ComputeStorageUsagePercent(status);

        var cpuRule = rules.FirstOrDefault(r => r.RuleType == AlertRuleType.NodeCpuHigh);
        if (cpuRule?.ThresholdPercent is double cpuThreshold)
        {
            await EvaluateThresholdRuleAsync(
                cpuRule, node, cpuPct, cpuThreshold, isMuted,
                title: $"High CPU Usage: {node.Name}",
                message: $"Node '{node.Name}' CPU usage is {cpuPct:F1}% (threshold {cpuThreshold:F1}%).",
                ct);
        }

        var memRule = rules.FirstOrDefault(r => r.RuleType == AlertRuleType.NodeMemoryHigh);
        if (memRule?.ThresholdPercent is double memThreshold && status.MemoryTotalBytes > 0)
        {
            await EvaluateThresholdRuleAsync(
                memRule, node, memPct, memThreshold, isMuted,
                title: $"High Memory Usage: {node.Name}",
                message: $"Node '{node.Name}' memory usage is {memPct:F1}% (threshold {memThreshold:F1}%).",
                ct);
        }

        var storageRule = rules.FirstOrDefault(r => r.RuleType == AlertRuleType.NodeStorageHigh);
        if (storageRule?.ThresholdPercent is double storageThreshold && storagePct.HasValue)
        {
            await EvaluateThresholdRuleAsync(
                storageRule, node, storagePct.Value, storageThreshold, isMuted,
                title: $"High Storage Usage: {node.Name}",
                message: $"Node '{node.Name}' storage usage is {storagePct.Value:F1}% (threshold {storageThreshold:F1}%).",
                ct);
        }
    }

    public async Task EvaluateVmUnexpectedStopAsync(VirtualMachine vm, bool isRunningOnHypervisor, bool isMuted, CancellationToken ct = default)
    {
        var rule = await _db.AlertRules
            .FirstOrDefaultAsync(r => r.IsEnabled && r.RuleType == AlertRuleType.VmUnexpectedStop, ct);

        if (rule == null) return;

        var dedupKey = BuildVmKey(vm.Id, AlertRuleType.VmUnexpectedStop);

        if (!isRunningOnHypervisor && vm.Status == VmStatus.Running)
        {
            var count = _streaks.Increment(dedupKey);
            if (count >= Math.Max(1, rule.ConsecutiveFailuresRequired) && !isMuted)
            {
                vm.Status = VmStatus.Stopped;
                vm.LastError = "Detected unexpected stop on hypervisor.";
                vm.UpdatedAt = DateTime.UtcNow;

                await OpenOrTouchIncidentAsync(
                    rule,
                    AlertTargetType.VirtualMachine,
                    vm.Id,
                    vm.Hostname,
                    targetUserId: vm.UserId,
                    dedupKey,
                    title: $"VM Unexpectedly Stopped: {vm.Hostname}",
                    message: $"Virtual machine '{vm.Hostname}' was expected to be Running but was detected Stopped on the hypervisor without a user-initiated stop.",
                    currentValue: null,
                    thresholdValue: null,
                    ct);
            }
        }
        else if (isRunningOnHypervisor)
        {
            _streaks.Reset(dedupKey);
            await AutoResolveIncidentAsync(dedupKey, "System (VM Running)", ct);
        }
    }

    private async Task EvaluateThresholdRuleAsync(
        AlertRule rule,
        ProxmoxNode node,
        double currentValue,
        double threshold,
        bool isMuted,
        string title,
        string message,
        CancellationToken ct)
    {
        var dedupKey = BuildNodeKey(node.Id, rule.RuleType);
        var resolveThreshold = Math.Max(0, threshold - Math.Max(0, rule.HysteresisPercent));

        if (currentValue >= threshold)
        {
            var count = _streaks.Increment(dedupKey);
            if (count >= Math.Max(1, rule.ConsecutiveFailuresRequired) && !isMuted)
            {
                await OpenOrTouchIncidentAsync(
                    rule,
                    AlertTargetType.Node,
                    node.Id,
                    node.Name,
                    targetUserId: null,
                    dedupKey,
                    title,
                    message,
                    currentValue,
                    threshold,
                    ct);
            }
        }
        else if (currentValue <= resolveThreshold)
        {
            _streaks.Reset(dedupKey);
            await AutoResolveIncidentAsync(dedupKey, "System (Recovered)", ct);
        }
        else
        {
            // Inside hysteresis band: keep existing open incident alive without flapping; reset streak if no incident open
            var existing = await FindActiveIncidentAsync(dedupKey, ct);
            if (existing != null)
            {
                existing.LastSeenAtUtc = DateTime.UtcNow;
                existing.CurrentValue = currentValue;
                await _db.SaveChangesAsync(ct);
            }
            else
            {
                _streaks.Reset(dedupKey);
            }
        }
    }

    private async Task OpenOrTouchIncidentAsync(
        AlertRule rule,
        AlertTargetType targetType,
        Guid targetId,
        string targetName,
        string? targetUserId,
        string dedupKey,
        string title,
        string message,
        double? currentValue,
        double? thresholdValue,
        CancellationToken ct)
    {
        var existing = await FindActiveIncidentAsync(dedupKey, ct);
        var now = DateTime.UtcNow;

        if (existing != null)
        {
            existing.LastSeenAtUtc = now;
            existing.CurrentValue = currentValue;
            existing.ThresholdValue = thresholdValue;
            existing.Message = message;
            await _db.SaveChangesAsync(ct);
            return;
        }

        var incident = new AlertIncident
        {
            AlertRuleId = rule.Id,
            RuleType = rule.RuleType,
            Severity = rule.Severity,
            Status = AlertIncidentStatus.Open,
            TargetType = targetType,
            TargetId = targetId,
            TargetName = targetName,
            TargetUserId = targetUserId,
            Title = title,
            Message = message,
            CurrentValue = currentValue,
            ThresholdValue = thresholdValue,
            DeduplicationKey = dedupKey,
            OpenedAtUtc = now,
            LastSeenAtUtc = now,
            OpenNotificationSent = true
        };

        _db.AlertIncidents.Add(incident);
        await _db.SaveChangesAsync(ct);

        await _notifications.NotifyIncidentAsync(incident, isResolved: false, ct);
    }

    private async Task AutoResolveIncidentAsync(string dedupKey, string resolvedBy, CancellationToken ct)
    {
        var active = await FindActiveIncidentAsync(dedupKey, ct);
        if (active == null) return;

        var now = DateTime.UtcNow;
        active.Status = AlertIncidentStatus.Resolved;
        active.ResolvedAtUtc = now;
        active.ResolvedBy = resolvedBy;
        active.LastSeenAtUtc = now;

        var shouldNotify = !active.ResolvedNotificationSent;
        active.ResolvedNotificationSent = true;
        await _db.SaveChangesAsync(ct);

        if (shouldNotify)
        {
            await _notifications.NotifyIncidentAsync(active, isResolved: true, ct);
        }
    }

    private Task<AlertIncident?> FindActiveIncidentAsync(string dedupKey, CancellationToken ct) =>
        _db.AlertIncidents
            .FirstOrDefaultAsync(i => i.DeduplicationKey == dedupKey && i.Status != AlertIncidentStatus.Resolved, ct);

    public static string BuildNodeKey(Guid nodeId, AlertRuleType ruleType) => $"node:{nodeId:N}:{ruleType}";

    public static string BuildVmKey(Guid vmId, AlertRuleType ruleType) => $"vm:{vmId:N}:{ruleType}";

    public static double ComputeMemoryUsagePercent(ProxmoxNodeStatus status)
    {
        if (status.MemoryTotalBytes <= 0) return 0;
        return Math.Round(Math.Clamp((double)status.MemoryUsedBytes / status.MemoryTotalBytes * 100.0, 0, 100), 1);
    }

    public static double? ComputeStorageUsagePercent(ProxmoxNodeStatus status)
    {
        double? maxPct = null;

        if (status.Storages != null && status.Storages.Count > 0)
        {
            foreach (var st in status.Storages.Where(s => s.Active && s.TotalBytes > 0))
            {
                var pct = Math.Clamp((double)st.UsedBytes / st.TotalBytes * 100.0, 0, 100);
                if (!maxPct.HasValue || pct > maxPct.Value)
                    maxPct = pct;
            }
        }

        if (!maxPct.HasValue && status.RootFsTotalBytes > 0)
        {
            maxPct = Math.Clamp((double)status.RootFsUsedBytes / status.RootFsTotalBytes * 100.0, 0, 100);
        }

        return maxPct.HasValue ? Math.Round(maxPct.Value, 1) : null;
    }
}
