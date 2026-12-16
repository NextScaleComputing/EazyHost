using System.Text.Json;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace EazyHost.UnitTests;

public class MonitoringAndAlertsTests
{
    private sealed class FakeNotificationService : IAlertNotificationService
    {
        public List<(AlertIncident Incident, bool IsResolved)> Sent { get; } = new();

        public Task NotifyIncidentAsync(AlertIncident incident, bool isResolved, CancellationToken ct = default)
        {
            Sent.Add((incident, isResolved));
            return Task.CompletedTask;
        }

        public Task<ServiceResult> SendTestNotificationAsync(AlertChannel channel, CancellationToken ct = default) =>
            Task.FromResult(ServiceResult.Ok());
    }

    private sealed class PassThroughSecretProtector : ISecretProtector
    {
        public string Protect(string plaintext) => $"enc:{plaintext}";
        public string Unprotect(string ciphertext) => ciphertext.StartsWith("enc:") ? ciphertext[4..] : ciphertext;
    }

    [Fact]
    public async Task NodeOffline_RequiresConsecutiveFailures_OpensOnce_AndAutoResolves()
    {
        await using var db = TestDbFactory.Create();
        var node = new ProxmoxNode { Name = "PVE-01", Host = "10.0.0.10", IsActive = true };
        db.ProxmoxNodes.Add(node);
        db.AlertRules.Add(new AlertRule
        {
            Name = "Node Offline",
            RuleType = AlertRuleType.NodeOffline,
            Severity = AlertSeverity.Critical,
            ConsecutiveFailuresRequired = 2,
            IsEnabled = true
        });
        await db.SaveChangesAsync();

        var notifier = new FakeNotificationService();
        var evaluator = new AlertEvaluationService(db, notifier, new MonitoringStreakTracker());

        // Poll 1 offline: streak = 1 (< 2), should NOT open incident
        await evaluator.EvaluateNodeHealthAsync(node, new ProxmoxNodeStatus { IsOnline = false, ErrorMessage = "Timeout" }, isMuted: false);
        Assert.Empty(db.AlertIncidents);
        Assert.Empty(notifier.Sent);

        // Poll 2 offline: streak = 2, opens incident & sends 1 Open notification
        await evaluator.EvaluateNodeHealthAsync(node, new ProxmoxNodeStatus { IsOnline = false, ErrorMessage = "Timeout" }, isMuted: false);
        Assert.Single(db.AlertIncidents);
        Assert.Single(notifier.Sent);
        Assert.False(notifier.Sent[0].IsResolved);

        // Poll 3 offline: still only 1 active incident, no duplicate notification
        await evaluator.EvaluateNodeHealthAsync(node, new ProxmoxNodeStatus { IsOnline = false, ErrorMessage = "Timeout" }, isMuted: false);
        Assert.Single(db.AlertIncidents);
        Assert.Single(notifier.Sent);

        // Poll 4 online: auto-resolves incident & sends 1 Resolved notification
        await evaluator.EvaluateNodeHealthAsync(node, new ProxmoxNodeStatus { IsOnline = true, CpuUsagePercent = 12 }, isMuted: false);
        var incident = db.AlertIncidents.Single();
        Assert.Equal(AlertIncidentStatus.Resolved, incident.Status);
        Assert.NotNull(incident.ResolvedAtUtc);
        Assert.Equal(2, notifier.Sent.Count);
        Assert.True(notifier.Sent[1].IsResolved);
    }

    [Fact]
    public async Task NodeCpuHigh_AppliesHysteresisBandBeforeResolving()
    {
        await using var db = TestDbFactory.Create();
        var node = new ProxmoxNode { Name = "PVE-02", Host = "10.0.0.11", IsActive = true };
        db.ProxmoxNodes.Add(node);
        db.AlertRules.Add(new AlertRule
        {
            Name = "High CPU",
            RuleType = AlertRuleType.NodeCpuHigh,
            Severity = AlertSeverity.Warning,
            ThresholdPercent = 90.0,
            HysteresisPercent = 5.0,
            ConsecutiveFailuresRequired = 2,
            IsEnabled = true
        });
        await db.SaveChangesAsync();

        var notifier = new FakeNotificationService();
        var evaluator = new AlertEvaluationService(db, notifier, new MonitoringStreakTracker());

        // 2 consecutive polls at >= 90% -> opens incident
        await evaluator.EvaluateNodeHealthAsync(node, new ProxmoxNodeStatus { IsOnline = true, CpuUsagePercent = 92 }, isMuted: false);
        await evaluator.EvaluateNodeHealthAsync(node, new ProxmoxNodeStatus { IsOnline = true, CpuUsagePercent = 94 }, isMuted: false);
        Assert.Single(db.AlertIncidents);
        Assert.Equal(AlertIncidentStatus.Open, db.AlertIncidents.Single().Status);

        // 87% is inside hysteresis band (85 < 87 < 90) -> must stay Open
        await evaluator.EvaluateNodeHealthAsync(node, new ProxmoxNodeStatus { IsOnline = true, CpuUsagePercent = 87 }, isMuted: false);
        Assert.Equal(AlertIncidentStatus.Open, db.AlertIncidents.Single().Status);

        // 84% is <= 85% (90 - 5) -> must auto-resolve
        await evaluator.EvaluateNodeHealthAsync(node, new ProxmoxNodeStatus { IsOnline = true, CpuUsagePercent = 84 }, isMuted: false);
        Assert.Equal(AlertIncidentStatus.Resolved, db.AlertIncidents.Single().Status);
        Assert.Equal(2, notifier.Sent.Count);
        Assert.True(notifier.Sent[1].IsResolved);
    }

    [Fact]
    public async Task MaintenanceMute_SuppressesNewIncidents()
    {
        await using var db = TestDbFactory.Create();
        var node = new ProxmoxNode { Name = "PVE-Maint", Host = "10.0.0.12", IsActive = true };
        db.ProxmoxNodes.Add(node);
        db.AlertRules.Add(new AlertRule
        {
            Name = "Node Offline",
            RuleType = AlertRuleType.NodeOffline,
            Severity = AlertSeverity.Critical,
            ConsecutiveFailuresRequired = 1,
            IsEnabled = true
        });
        await db.SaveChangesAsync();

        var notifier = new FakeNotificationService();
        var evaluator = new AlertEvaluationService(db, notifier, new MonitoringStreakTracker());

        await evaluator.EvaluateNodeHealthAsync(node, new ProxmoxNodeStatus { IsOnline = false }, isMuted: true);
        await evaluator.EvaluateNodeHealthAsync(node, new ProxmoxNodeStatus { IsOnline = false }, isMuted: true);

        Assert.Empty(db.AlertIncidents);
        Assert.Empty(notifier.Sent);
    }

    [Fact]
    public async Task VmUnexpectedStop_AlertsForRunningVm_IgnoresUserStoppedVm()
    {
        await using var db = TestDbFactory.Create();
        var node = new ProxmoxNode { Name = "PVE-01", Host = "10.0.0.10", IsActive = true };
        var runningVm = new VirtualMachine { Hostname = "web-prod-01", UserId = "user-a", ProxmoxNode = node, Status = VmStatus.Running };
        var stoppedVm = new VirtualMachine { Hostname = "dev-stopped-01", UserId = "user-a", ProxmoxNode = node, Status = VmStatus.Stopped };
        db.ProxmoxNodes.Add(node);
        db.VirtualMachines.AddRange(runningVm, stoppedVm);
        db.AlertRules.Add(new AlertRule
        {
            Name = "VM Unexpected Stop",
            RuleType = AlertRuleType.VmUnexpectedStop,
            Severity = AlertSeverity.Critical,
            ConsecutiveFailuresRequired = 2,
            IsEnabled = true
        });
        await db.SaveChangesAsync();

        var notifier = new FakeNotificationService();
        var evaluator = new AlertEvaluationService(db, notifier, new MonitoringStreakTracker());

        // User-stopped VM should never trigger unexpected stop
        await evaluator.EvaluateVmUnexpectedStopAsync(stoppedVm, isRunningOnHypervisor: false, isMuted: false);
        await evaluator.EvaluateVmUnexpectedStopAsync(stoppedVm, isRunningOnHypervisor: false, isMuted: false);
        Assert.Empty(db.AlertIncidents);

        // Running VM detected stopped twice -> opens incident & marks VM Stopped
        await evaluator.EvaluateVmUnexpectedStopAsync(runningVm, isRunningOnHypervisor: false, isMuted: false);
        Assert.Empty(db.AlertIncidents);
        await evaluator.EvaluateVmUnexpectedStopAsync(runningVm, isRunningOnHypervisor: false, isMuted: false);
        Assert.Single(db.AlertIncidents);
        Assert.Equal(VmStatus.Stopped, runningVm.Status);
        Assert.Equal("user-a", db.AlertIncidents.Single().TargetUserId);

        // VM comes back running -> auto-resolves incident
        await evaluator.EvaluateVmUnexpectedStopAsync(runningVm, isRunningOnHypervisor: true, isMuted: false);
        Assert.Equal(AlertIncidentStatus.Resolved, db.AlertIncidents.Single().Status);
    }

    [Fact]
    public void NotificationPayloads_FormatDiscordSlackGeneric_AndComputeValidHmac()
    {
        var incident = new AlertIncident
        {
            RuleType = AlertRuleType.NodeCpuHigh,
            Severity = AlertSeverity.Critical,
            Status = AlertIncidentStatus.Open,
            TargetType = AlertTargetType.Node,
            TargetId = Guid.NewGuid(),
            TargetName = "PVE-01",
            Title = "High CPU Usage: PVE-01",
            Message = "CPU is 95.0%",
            CurrentValue = 95.0,
            ThresholdValue = 90.0
        };

        var discordJson = AlertNotificationService.BuildPayloadJson(AlertChannelType.Discord, incident, isResolved: false, isTest: false);
        using (var doc = JsonDocument.Parse(discordJson))
        {
            Assert.True(doc.RootElement.TryGetProperty("embeds", out var embeds));
            Assert.Equal(1, embeds.GetArrayLength());
            Assert.Contains("[CRITICAL]", embeds[0].GetProperty("title").GetString());
        }

        var slackJson = AlertNotificationService.BuildPayloadJson(AlertChannelType.Slack, incident, isResolved: true, isTest: false);
        using (var doc = JsonDocument.Parse(slackJson))
        {
            Assert.Contains("[RESOLVED]", doc.RootElement.GetProperty("text").GetString());
            Assert.True(doc.RootElement.TryGetProperty("attachments", out _));
        }

        var genericJson = AlertNotificationService.BuildPayloadJson(AlertChannelType.GenericWebhook, incident, isResolved: false, isTest: false);
        using (var doc = JsonDocument.Parse(genericJson))
        {
            Assert.Equal("alert.opened", doc.RootElement.GetProperty("event").GetString());
            Assert.Equal("PVE-01", doc.RootElement.GetProperty("targetName").GetString());
        }

        var sig1 = AlertNotificationService.ComputeHmacSha256Hex(genericJson, "super-secret");
        var sig2 = AlertNotificationService.ComputeHmacSha256Hex(genericJson, "super-secret");
        var sigOther = AlertNotificationService.ComputeHmacSha256Hex(genericJson, "wrong-secret");
        Assert.Equal(64, sig1.Length);
        Assert.Equal(sig1, sig2);
        Assert.NotEqual(sig1, sigOther);
    }

    [Fact]
    public async Task HealthMonitorService_EnforcesRbacScoping_AndPrunesOldSnapshots()
    {
        await using var db = TestDbFactory.Create();
        var node = new ProxmoxNode { Name = "PVE-01", Host = "10.0.0.10", IsActive = true };
        var sharedVmId = Guid.NewGuid();
        var otherVmId = Guid.NewGuid();
        var ownVmId = Guid.NewGuid();

        db.ProxmoxNodes.Add(node);
        db.VirtualMachineShares.Add(new VirtualMachineShare
        {
            VirtualMachineId = sharedVmId,
            SharedWithUserId = "user-1",
            Permission = VmSharePermission.Viewer
        });

        db.AlertIncidents.AddRange(
            new AlertIncident
            {
                RuleType = AlertRuleType.NodeOffline,
                Severity = AlertSeverity.Critical,
                Status = AlertIncidentStatus.Open,
                TargetType = AlertTargetType.Node,
                TargetId = node.Id,
                TargetName = node.Name,
                Title = "Node Down",
                Message = "Down",
                DeduplicationKey = "k1"
            },
            new AlertIncident
            {
                RuleType = AlertRuleType.VmUnexpectedStop,
                Severity = AlertSeverity.Critical,
                Status = AlertIncidentStatus.Open,
                TargetType = AlertTargetType.VirtualMachine,
                TargetId = ownVmId,
                TargetName = "my-vm",
                TargetUserId = "user-1",
                Title = "My VM Stopped",
                Message = "Stopped",
                DeduplicationKey = "k2"
            },
            new AlertIncident
            {
                RuleType = AlertRuleType.VmUnexpectedStop,
                Severity = AlertSeverity.Critical,
                Status = AlertIncidentStatus.Open,
                TargetType = AlertTargetType.VirtualMachine,
                TargetId = sharedVmId,
                TargetName = "shared-vm",
                TargetUserId = "user-2",
                Title = "Shared VM Stopped",
                Message = "Stopped",
                DeduplicationKey = "k3"
            },
            new AlertIncident
            {
                RuleType = AlertRuleType.VmUnexpectedStop,
                Severity = AlertSeverity.Critical,
                Status = AlertIncidentStatus.Open,
                TargetType = AlertTargetType.VirtualMachine,
                TargetId = otherVmId,
                TargetName = "other-vm",
                TargetUserId = "user-2",
                Title = "Other VM Stopped",
                Message = "Stopped",
                DeduplicationKey = "k4"
            });

        db.NodeHealthSnapshots.AddRange(
            new NodeHealthSnapshot { ProxmoxNodeId = node.Id, IsOnline = true, RecordedAtUtc = DateTime.UtcNow.AddDays(-10) },
            new NodeHealthSnapshot { ProxmoxNodeId = node.Id, IsOnline = true, RecordedAtUtc = DateTime.UtcNow.AddHours(-2) });

        await db.SaveChangesAsync();

        var service = new HealthMonitorService(
            db,
            proxmox: null!,
            hyperV: null!,
            pbs: null!,
            dockerHost: null!,
            evaluator: null!,
            options: Options.Create(new MonitoringOptions()),
            logger: NullLogger<HealthMonitorService>.Instance);

        var adminIncidents = await service.GetIncidentsForUserAsync("admin-1", isAdmin: true);
        var userIncidents = await service.GetIncidentsForUserAsync("user-1", isAdmin: false);

        Assert.Equal(4, adminIncidents.Count);
        Assert.Equal(2, userIncidents.Count);
        Assert.DoesNotContain(userIncidents, i => i.TargetType == AlertTargetType.Node);
        Assert.DoesNotContain(userIncidents, i => i.TargetId == otherVmId);
        Assert.Equal(2, await service.GetActiveIncidentCountForUserAsync("user-1", isAdmin: false));

        var pruned = await service.PruneOldSnapshotsAsync(retentionDays: 7);
        Assert.Equal(1, pruned);
        Assert.Single(db.NodeHealthSnapshots);
    }

    [Fact]
    public async Task AlertManagementService_EncryptsChannelSecrets_AndMasksUrl()
    {
        await using var db = TestDbFactory.Create();
        var protector = new PassThroughSecretProtector();
        var service = new AlertManagementService(db, protector, new FakeNotificationService());

        var bad = await service.CreateChannelAsync(new AlertChannelFormModel
        {
            Name = "Invalid",
            ChannelType = AlertChannelType.Discord,
            WebhookUrl = "not-a-url"
        });
        Assert.False(bad.Success);

        var created = await service.CreateChannelAsync(new AlertChannelFormModel
        {
            Name = "Ops Webhook",
            ChannelType = AlertChannelType.GenericWebhook,
            WebhookUrl = "https://hooks.example.com/services/T000/B000/SECRET9999",
            SigningSecret = "my-hmac-key",
            MinSeverity = AlertSeverity.Warning,
            NotifyOnResolved = true,
            IsEnabled = true
        });
        Assert.True(created.Success);
        Assert.StartsWith("enc:", created.Data!.EncryptedWebhookUrl);
        Assert.StartsWith("enc:", created.Data.EncryptedSigningSecret);

        var list = await service.GetChannelsAsync();
        Assert.Single(list);
        Assert.True(list[0].HasSigningSecret);
        Assert.DoesNotContain("SECRET9999", list[0].MaskedWebhookUrl);
        Assert.Contains("hooks.example.com", list[0].MaskedWebhookUrl);
    }
}
