using System.ComponentModel;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace EazyHost.Api.Mcp.Tools;

[McpServerToolType]
public sealed class MonitoringMcpTools
{
    private readonly IHealthMonitorService _monitor;
    private readonly IAlertManagementService _alertManagement;
    private readonly IMcpUserContext _user;

    public MonitoringMcpTools(
        IHealthMonitorService monitor,
        IAlertManagementService alertManagement,
        IMcpUserContext user)
    {
        _monitor = monitor;
        _alertManagement = alertManagement;
        _user = user;
    }

    [McpServerTool(Name = "get_monitoring_overview", ReadOnly = true, Idempotent = true)]
    [Description("Admin-only infrastructure health overview including online/offline node counts, node sparklines, and active alert incidents.")]
    public async Task<string> GetMonitoringOverviewAsync(CancellationToken ct = default)
    {
        _user.RequireAdmin();
        var overview = await _monitor.GetOverviewAsync(ct);
        return McpJson.Serialize(overview);
    }

    [McpServerTool(Name = "get_node_health", ReadOnly = true, Idempotent = true)]
    [Description("Admin-only health summaries for all active infrastructure nodes including CPU/RAM/storage metrics, uptime percentage, and sparkline history.")]
    public async Task<string> GetNodeHealthAsync(
        [Description("History window in hours for uptime and sparklines (1-168, default 24).")] int hours = 24,
        CancellationToken ct = default)
    {
        _user.RequireAdmin();
        var clampedHours = Math.Clamp(hours, 1, 168);
        var nodes = await _monitor.GetNodeHealthSummariesAsync(clampedHours, ct);
        return McpJson.Serialize(new { hours = clampedHours, count = nodes.Count, nodes });
    }

    [McpServerTool(Name = "list_alert_incidents", ReadOnly = true, Idempotent = true)]
    [Description("Lists health monitoring alert incidents scoped to the caller (admins see all; users see incidents for their VMs).")]
    public async Task<string> ListAlertIncidentsAsync(
        [Description("Optional status filter: Open, Acknowledged, or Resolved.")] string? status = null,
        [Description("Maximum number of incidents to return (1-200, default 50).")] int take = 50,
        CancellationToken ct = default)
    {
        _user.RequireAuthenticated();

        AlertIncidentStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<AlertIncidentStatus>(status, ignoreCase: true, out var s))
                throw new McpException($"Invalid incident status '{status}'. Valid values: {string.Join(", ", Enum.GetNames<AlertIncidentStatus>())}.");
            parsedStatus = s;
        }

        var incidents = await _monitor.GetIncidentsForUserAsync(_user.UserId, _user.IsAdmin, parsedStatus, Math.Clamp(take, 1, 200), ct);
        return McpJson.Serialize(new { count = incidents.Count, incidents });
    }

    [McpServerTool(Name = "acknowledge_alert_incident", Destructive = false, Idempotent = true)]
    [Description("Marks an Open alert incident as Acknowledged.")]
    public async Task<string> AcknowledgeAlertIncidentAsync(
        [Description("The alert incident GUID.")] Guid incidentId,
        CancellationToken ct = default)
    {
        _user.RequireWrite();

        var res = await _monitor.AcknowledgeIncidentAsync(incidentId, _user.DisplayName, _user.UserId, _user.IsAdmin, ct);
        if (!res.Success)
            throw new McpException(res.Error ?? "Failed to acknowledge incident.");

        return McpJson.Serialize(new { incidentId, status = "Acknowledged", acknowledgedBy = _user.DisplayName });
    }

    [McpServerTool(Name = "resolve_alert_incident", Destructive = false, Idempotent = true)]
    [Description("Marks an active alert incident as Resolved.")]
    public async Task<string> ResolveAlertIncidentAsync(
        [Description("The alert incident GUID.")] Guid incidentId,
        CancellationToken ct = default)
    {
        _user.RequireWrite();

        var res = await _monitor.ResolveIncidentAsync(incidentId, _user.DisplayName, _user.UserId, _user.IsAdmin, ct);
        if (!res.Success)
            throw new McpException(res.Error ?? "Failed to resolve incident.");

        return McpJson.Serialize(new { incidentId, status = "Resolved", resolvedBy = _user.DisplayName });
    }

    [McpServerTool(Name = "list_alert_rules", ReadOnly = true, Idempotent = true)]
    [Description("Admin-only list of configured monitoring alert rules, thresholds, severities, and enabled states.")]
    public async Task<string> ListAlertRulesAsync(CancellationToken ct = default)
    {
        _user.RequireAdmin();
        var rules = await _alertManagement.GetRulesAsync(ct);
        return McpJson.Serialize(new { count = rules.Count, rules });
    }
}
