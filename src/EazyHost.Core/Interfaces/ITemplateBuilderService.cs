using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Models;

namespace EazyHost.Core.Interfaces;

public interface ITemplateBuilderService
{
    Task<ServiceResult<ProxmoxNodeBuildResources>> GetNodeResourcesAsync(Guid nodeId, CancellationToken ct = default);
    Task<ServiceResult<string>> StartIsoDownloadAsync(Guid nodeId, string storage, string url, string filename, CancellationToken ct = default);
    Task<ServiceResult<string>> StartVirtIoIsoDownloadAsync(Guid nodeId, string storage, CancellationToken ct = default);
    Task<ServiceResult<ProxmoxTaskStatusInfo>> GetTaskStatusAsync(Guid nodeId, string upid, CancellationToken ct = default);
    Task<ServiceResult<ProxmoxBuilderVmSummary>> CreateBuilderVmAsync(Guid nodeId, ProxmoxCreateBuilderVmRequest request, bool startImmediately = true, CancellationToken ct = default);
    Task<ServiceResult<List<ProxmoxBuilderVmSummary>>> ListActiveBuilderVmsAsync(CancellationToken ct = default);
    Task<ServiceResult> PowerActionBuilderVmAsync(Guid nodeId, int vmId, VmPowerAction action, CancellationToken ct = default);
    Task<ServiceResult> DeleteBuilderVmAsync(Guid nodeId, int vmId, CancellationToken ct = default);
    Task<ServiceResult<OsTemplate>> FinalizeBuilderVmAsync(FinalizeBuilderVmRequest request, CancellationToken ct = default);
    Task<ServiceResult<List<ProxmoxTemplateImportCandidate>>> DiscoverProxmoxTemplatesAsync(Guid clusterId, CancellationToken ct = default);
    Task<ServiceResult<OsTemplate>> ImportProxmoxTemplateAsync(ImportProxmoxTemplateRequest request, CancellationToken ct = default);
}
