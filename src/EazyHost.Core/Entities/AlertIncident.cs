using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

public class AlertIncident
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid? AlertRuleId { get; set; }
    public AlertRule? AlertRule { get; set; }

    public AlertRuleType RuleType { get; set; }
    public AlertSeverity Severity { get; set; } = AlertSeverity.Warning;
    public AlertIncidentStatus Status { get; set; } = AlertIncidentStatus.Open;
    public AlertTargetType TargetType { get; set; }
    public Guid TargetId { get; set; }
    public string TargetName { get; set; } = string.Empty;
    public string? TargetUserId { get; set; }

    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public double? CurrentValue { get; set; }
    public double? ThresholdValue { get; set; }
    public string DeduplicationKey { get; set; } = string.Empty;

    public DateTime OpenedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastSeenAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? AcknowledgedAtUtc { get; set; }
    public string? AcknowledgedBy { get; set; }
    public DateTime? ResolvedAtUtc { get; set; }
    public string? ResolvedBy { get; set; }

    public bool OpenNotificationSent { get; set; }
    public bool ResolvedNotificationSent { get; set; }
}
