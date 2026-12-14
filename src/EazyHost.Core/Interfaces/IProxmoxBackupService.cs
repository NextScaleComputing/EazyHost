using EazyHost.Core.Entities;
using EazyHost.Core.Models;

namespace EazyHost.Core.Interfaces;

public interface IProxmoxBackupService
{
    Task<ProxmoxNodeStatus> TestConnectionAsync(ProxmoxNode node, CancellationToken ct = default);
    Task<List<PbsBackupSnapshot>> GetBackupsAsync(ProxmoxNode node, string? datastore = null, CancellationToken ct = default);
}
