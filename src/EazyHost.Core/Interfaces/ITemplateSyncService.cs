using EazyHost.Core.Models;

namespace EazyHost.Core.Interfaces;

public interface ITemplateSyncService
{
    Task<ServiceResult<int>> QueueSyncAsync(Guid osTemplateId, bool forceReplace = false, Guid? targetNodeId = null, CancellationToken ct = default);
}
