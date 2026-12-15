using EazyHost.Core.Enums;

namespace EazyHost.Core.Models;

public class MonitoringOptions
{
    public const string SectionName = "Monitoring";

    public bool Enabled { get; set; } = true;
    public int PollIntervalSeconds { get; set; } = 60;
    public int SnapshotIntervalMinutes { get; set; } = 5;
    public int SnapshotRetentionDays { get; set; } = 7;
    public bool VmStatusSyncEnabled { get; set; } = true;
}

public class NodeSparklinePointDto
{
    public DateTime RecordedAtUtc { get; set; }
    public bool IsOnline { get; set; }
    public double CpuUsagePercent { get; set; }
    public double MemoryUsagePercent { get; set; }
    public double StorageUsagePercent { get; set; }
}

public class NodeHealthSummaryDto
{
    public Guid NodeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public HypervisorType HypervisorType { get; set; }
    public string? ClusterName { get; set; }
    public bool? IsOnline { get; set; }
    public DateTime? LastHealthCheckUtc { get; set; }
    public double? CpuUsagePercent { get; set; }
    public double? MemoryUsagePercent { get; set; }
    public double? StorageUsagePercent { get; set; }
    public double? Uptime24hPercent { get; set; }
    public string? LastHealthError { get; set; }
    public int ConsecutiveHealthFailures { get; set; }
    public DateTime? AlertsMutedUntilUtc { get; set; }
    public bool IsMuted => AlertsMutedUntilUtc.HasValue && AlertsMutedUntilUtc.Value > DateTime.UtcNow;
    public int ActiveIncidentCount { get; set; }
    public List<NodeSparklinePointDto> Sparkline { get; set; } = new();
}

public class AlertIncidentDto
{
    public Guid Id { get; set; }
    public Guid? AlertRuleId { get; set; }
    public AlertRuleType RuleType { get; set; }
    public AlertSeverity Severity { get; set; }
    public AlertIncidentStatus Status { get; set; }
    public AlertTargetType TargetType { get; set; }
    public Guid TargetId { get; set; }
    public string TargetName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public double? CurrentValue { get; set; }
    public double? ThresholdValue { get; set; }
    public DateTime OpenedAtUtc { get; set; }
    public DateTime LastSeenAtUtc { get; set; }
    public DateTime? AcknowledgedAtUtc { get; set; }
    public string? AcknowledgedBy { get; set; }
    public DateTime? ResolvedAtUtc { get; set; }
    public string? ResolvedBy { get; set; }
}

public class MonitoringOverviewDto
{
    public int TotalActiveNodes { get; set; }
    public int OnlineNodes { get; set; }
    public int OfflineNodes { get; set; }
    public int UnknownNodes { get; set; }
    public int OpenIncidents { get; set; }
    public int AcknowledgedIncidents { get; set; }
    public int CriticalIncidents { get; set; }
    public List<NodeHealthSummaryDto> Nodes { get; set; } = new();
    public List<AlertIncidentDto> RecentIncidents { get; set; } = new();
}

public class AlertRuleFormModel
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public AlertSeverity Severity { get; set; } = AlertSeverity.Warning;
    public double? ThresholdPercent { get; set; }
    public double HysteresisPercent { get; set; } = 5.0;
    public int ConsecutiveFailuresRequired { get; set; } = 2;
    public bool IsEnabled { get; set; } = true;
}

public class AlertChannelFormModel
{
    public Guid? Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public AlertChannelType ChannelType { get; set; } = AlertChannelType.Discord;
    public string? WebhookUrl { get; set; }
    public string? SigningSecret { get; set; }
    public AlertSeverity MinSeverity { get; set; } = AlertSeverity.Warning;
    public bool NotifyOnResolved { get; set; } = true;
    public bool IsEnabled { get; set; } = true;
}

public class AlertChannelViewModel
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public AlertChannelType ChannelType { get; set; }
    public string MaskedWebhookUrl { get; set; } = string.Empty;
    public bool HasSigningSecret { get; set; }
    public AlertSeverity MinSeverity { get; set; }
    public bool NotifyOnResolved { get; set; }
    public bool IsEnabled { get; set; }
    public DateTime? LastDeliveredAtUtc { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
