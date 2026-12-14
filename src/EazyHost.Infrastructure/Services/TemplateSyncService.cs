using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Infrastructure.Services;

public sealed class TemplateSyncService : ITemplateSyncService
{
    private readonly EazyHostDbContext _db;
    private readonly IProxmoxService _proxmox;

    public TemplateSyncService(EazyHostDbContext db, IProxmoxService proxmox)
    {
        _db = db;
        _proxmox = proxmox;
    }

    public async Task<ServiceResult<int>> QueueSyncAsync(Guid osTemplateId, bool forceReplace = false, Guid? targetNodeId = null, CancellationToken ct = default)
    {
        var template = await _db.OsTemplates
            .Include(t => t.NodeReplicas)
            .FirstOrDefaultAsync(t => t.Id == osTemplateId, ct);
        if (template == null) return ServiceResult<int>.Fail("OS template not found.");
        if (template.ProxmoxTemplateVmId <= 0)
            return ServiceResult<int>.Fail("This template does not have a valid Proxmox Template VMID.");

        var clusterNodes = await _db.ProxmoxNodes
            .Where(n => n.IsActive &&
                        n.HypervisorType == HypervisorType.Proxmox &&
                        n.ProxmoxClusterId == template.ProxmoxClusterId)
            .OrderBy(n => n.NodeName)
            .ToListAsync(ct);

        if (clusterNodes.Count < 2)
            return ServiceResult<int>.Fail("At least 2 active Proxmox nodes in the cluster are required to sync templates.");

        var probeNode = clusterNodes[0];
        var masterNodeName = await _proxmox.FindVmNodeAsync(probeNode, template.ProxmoxTemplateVmId, ct);
        if (string.IsNullOrWhiteSpace(masterNodeName))
            return ServiceResult<int>.Fail($"Master template VMID {template.ProxmoxTemplateVmId} was not found in Proxmox cluster.");

        var targets = clusterNodes
            .Where(n => !n.NodeName.Equals(masterNodeName, StringComparison.OrdinalIgnoreCase))
            .Where(n => !targetNodeId.HasValue || n.Id == targetNodeId.Value)
            .ToList();

        var queued = 0;
        foreach (var node in targets)
        {
            var replica = template.NodeReplicas.FirstOrDefault(r => r.ProxmoxNodeId == node.Id);
            if (replica == null)
            {
                _db.OsTemplateNodeReplicas.Add(new OsTemplateNodeReplica
                {
                    OsTemplateId = template.Id,
                    ProxmoxNodeId = node.Id,
                    Status = TemplateReplicaStatus.Queued,
                    ForceReplace = forceReplace,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                });
                queued++;
                continue;
            }

            if (replica.Status is TemplateReplicaStatus.Queued or TemplateReplicaStatus.Syncing)
                continue;

            var liveMissing = replica.ProxmoxTemplateVmId.HasValue &&
                              !string.Equals(
                                  await _proxmox.FindVmNodeAsync(node, replica.ProxmoxTemplateVmId.Value, ct),
                                  node.NodeName,
                                  StringComparison.OrdinalIgnoreCase);

            if (forceReplace || replica.Status == TemplateReplicaStatus.Failed || !replica.ProxmoxTemplateVmId.HasValue || liveMissing)
            {
                replica.Status = TemplateReplicaStatus.Queued;
                replica.ForceReplace = forceReplace && !liveMissing;
                replica.LastError = null;
                replica.UpdatedAt = DateTime.UtcNow;
                queued++;
            }
        }

        if (queued > 0)
            await _db.SaveChangesAsync(ct);

        return ServiceResult<int>.Ok(queued);
    }
}
