using EazyHost.Core.Entities;
using EazyHost.Core.Models;

namespace EazyHost.Core.Interfaces;

public interface IStorageNasService
{
    Task<NasTelemetryStatus> GetTelemetryAsync(StorageNas nas, CancellationToken ct = default);
    Task<ServiceResult> AttachToProxmoxClusterAsync(ClusterStorageLink link, ProxmoxNode node, CancellationToken ct = default);
}
