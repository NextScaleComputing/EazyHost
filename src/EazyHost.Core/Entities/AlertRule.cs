using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

public class AlertRule
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = string.Empty;
    public AlertRuleType RuleType { get; set; }
    public AlertSeverity Severity { get; set; } = AlertSeverity.Warning;
    public double? ThresholdPercent { get; set; }
    public double HysteresisPercent { get; set; } = 5.0;
    public int ConsecutiveFailuresRequired { get; set; } = 2;
    public bool IsEnabled { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<AlertIncident> Incidents { get; set; } = new List<AlertIncident>();
}
