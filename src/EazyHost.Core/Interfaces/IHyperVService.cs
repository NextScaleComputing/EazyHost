using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Models;

namespace EazyHost.Core.Interfaces;

public interface IHyperVService
{
    Task<ProxmoxNodeStatus> TestConnectionAsync(ProxmoxNode node, CancellationToken ct = default);
    Task<HyperVProvisionResponse> ProvisionVmAsync(ProxmoxNode node, HyperVProvisionRequest request, CancellationToken ct = default);
    Task PowerActionAsync(ProxmoxNode node, string externalVmId, VmPowerAction action, CancellationToken ct = default);
    Task DeleteVmAsync(ProxmoxNode node, string externalVmId, CancellationToken ct = default);
    Task<ProxmoxVmStats> GetVmStatsAsync(ProxmoxNode node, string externalVmId, CancellationToken ct = default);
    Task<List<ProxmoxClusterVmInfo>> ListClusterVmsAsync(ProxmoxNode node, CancellationToken ct = default);
    Task<HyperVVmInspection> InspectVmAsync(ProxmoxNode node, string externalVmId, CancellationToken ct = default);
    Task<HyperVExportSessionResponse> CreateExportSessionAsync(ProxmoxNode node, string externalVmId, HyperVExportSessionRequest request, CancellationToken ct = default);
    Task CloseExportSessionAsync(ProxmoxNode node, string sessionId, CancellationToken ct = default);
    string BuildExportDiskUrl(ProxmoxNode node, string token);
}
