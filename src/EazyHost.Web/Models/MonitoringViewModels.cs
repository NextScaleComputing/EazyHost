using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Models;

namespace EazyHost.Web.Models;

public class AlertsIndexViewModel
{
    public bool IsAdmin { get; set; }
    public string ActiveFilter { get; set; } = "active";
    public List<AlertIncidentDto> Incidents { get; set; } = new();
    public List<NodeHealthSummaryDto> Nodes { get; set; } = new();
    public int OpenCount { get; set; }
    public int AcknowledgedCount { get; set; }
    public int ResolvedCount { get; set; }
}

public class AlertSettingsViewModel
{
    public List<AlertRule> Rules { get; set; } = new();
    public List<AlertChannelViewModel> Channels { get; set; } = new();
    public MonitoringOptions Options { get; set; } = new();
}
