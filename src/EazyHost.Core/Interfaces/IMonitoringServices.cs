using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Models;

namespace EazyHost.Core.Interfaces;

public interface IHealthMonitorService
{
    Task PollAllAsync(CancellationToken ct = default);
    Task<MonitoringOverviewDto> GetOverviewAsync(CancellationToken ct = default);
    Task<List<NodeHealthSummaryDto>> GetNodeHealthSummariesAsync(int sparklineHours = 24, CancellationToken ct = default);
    Task<List<AlertIncidentDto>> GetIncidentsForUserAsync(string userId, bool isAdmin, AlertIncidentStatus? status = null, int take = 100, CancellationToken ct = default);
    Task<int> GetActiveIncidentCountForUserAsync(string userId, bool isAdmin, CancellationToken ct = default);
    Task<ServiceResult> AcknowledgeIncidentAsync(Guid incidentId, string actorName, string userId, bool isAdmin, CancellationToken ct = default);
    Task<ServiceResult> ResolveIncidentAsync(Guid incidentId, string actorName, string userId, bool isAdmin, CancellationToken ct = default);
    Task<ServiceResult> SetNodeMuteAsync(Guid nodeId, DateTime? mutedUntilUtc, CancellationToken ct = default);
    Task<ServiceResult> SetVmMuteAsync(Guid vmId, DateTime? mutedUntilUtc, string userId, bool isAdmin, CancellationToken ct = default);
    Task<int> PruneOldSnapshotsAsync(int retentionDays, CancellationToken ct = default);
}

public interface IAlertEvaluationService
{
    Task EvaluateNodeHealthAsync(ProxmoxNode node, ProxmoxNodeStatus status, bool isMuted, CancellationToken ct = default);
    Task EvaluateVmUnexpectedStopAsync(VirtualMachine vm, bool isRunningOnHypervisor, bool isMuted, CancellationToken ct = default);
}

public interface IAlertNotificationService
{
    Task NotifyIncidentAsync(AlertIncident incident, bool isResolved, CancellationToken ct = default);
    Task<ServiceResult> SendTestNotificationAsync(AlertChannel channel, CancellationToken ct = default);
}

public interface IAlertManagementService
{
    Task<List<AlertRule>> GetRulesAsync(CancellationToken ct = default);
    Task<ServiceResult<AlertRule>> UpdateRuleAsync(AlertRuleFormModel model, CancellationToken ct = default);
    Task<ServiceResult> ToggleRuleAsync(Guid id, CancellationToken ct = default);

    Task<List<AlertChannelViewModel>> GetChannelsAsync(CancellationToken ct = default);
    Task<ServiceResult<AlertChannel>> CreateChannelAsync(AlertChannelFormModel model, CancellationToken ct = default);
    Task<ServiceResult<AlertChannel>> UpdateChannelAsync(Guid id, AlertChannelFormModel model, CancellationToken ct = default);
    Task<ServiceResult> ToggleChannelAsync(Guid id, CancellationToken ct = default);
    Task<ServiceResult> DeleteChannelAsync(Guid id, CancellationToken ct = default);
    Task<ServiceResult> TestChannelAsync(Guid id, CancellationToken ct = default);
}
