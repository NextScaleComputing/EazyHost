using System.Text.RegularExpressions;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EazyHost.Infrastructure.Workers;

public sealed partial class TemplateSyncWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TemplateSyncWorker> _logger;

    public TemplateSyncWorker(IServiceScopeFactory scopeFactory, ILogger<TemplateSyncWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("EazyHost TemplateSyncWorker started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessNextReplicaAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error in TemplateSyncWorker loop.");
            }

            await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
        }
    }

    private async Task ProcessNextReplicaAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EazyHostDbContext>();
        var proxmox = scope.ServiceProvider.GetRequiredService<IProxmoxService>();

        var replica = await db.OsTemplateNodeReplicas
            .Include(r => r.OsTemplate)
            .Include(r => r.ProxmoxNode)
            .Where(r => r.Status == TemplateReplicaStatus.Queued)
            .OrderBy(r => r.UpdatedAt)
            .FirstOrDefaultAsync(ct);

        if (replica == null) return;

        replica.Status = TemplateReplicaStatus.Syncing;
        replica.LastError = null;
        replica.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        var targetNode = replica.ProxmoxNode;
        var template = replica.OsTemplate;
        int? tempVmId = null;
        string? sourceNodeName = null;

        try
        {
            sourceNodeName = await proxmox.FindVmNodeAsync(targetNode, template.ProxmoxTemplateVmId, ct);
            if (string.IsNullOrWhiteSpace(sourceNodeName))
                throw new InvalidOperationException($"Master template VMID {template.ProxmoxTemplateVmId} was not found in Proxmox.");

            if (sourceNodeName.Equals(targetNode.NodeName, StringComparison.OrdinalIgnoreCase))
            {
                replica.ProxmoxTemplateVmId = template.ProxmoxTemplateVmId;
                replica.Status = TemplateReplicaStatus.Synced;
                replica.ForceReplace = false;
                replica.SyncedAtUtc = DateTime.UtcNow;
                replica.UpdatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                return;
            }

            if (replica.ForceReplace && replica.ProxmoxTemplateVmId.HasValue && replica.ProxmoxTemplateVmId.Value != template.ProxmoxTemplateVmId)
            {
                var delUpid = await proxmox.DeleteVmOnNodeAsync(targetNode, targetNode.NodeName, replica.ProxmoxTemplateVmId.Value, ct);
                if (!string.IsNullOrWhiteSpace(delUpid))
                    await proxmox.WaitForTaskAsync(targetNode, delUpid, ct);
                replica.ProxmoxTemplateVmId = null;
                await db.SaveChangesAsync(ct);
            }

            var newVmId = await proxmox.GetNextAvailableTemplateVmIdAsync(targetNode, 9000, 9999, ct);
            tempVmId = newVmId;
            var replicaName = SanitizeProxmoxName($"{template.Slug}-{targetNode.NodeName}");

            var cloneUpid = await proxmox.CloneTemplateOnNodeAsync(
                targetNode,
                sourceNodeName,
                template.ProxmoxTemplateVmId,
                newVmId,
                replicaName,
                storage: null,
                ct);
            await proxmox.WaitForTaskAsync(targetNode, cloneUpid, ct);

            var migrateUpid = await proxmox.MigrateVmAsync(
                targetNode,
                sourceNodeName,
                newVmId,
                targetNode.NodeName,
                online: false,
                targetStorage: targetNode.StoragePool,
                withLocalDisks: true,
                ct);
            await proxmox.WaitForTaskAsync(targetNode, migrateUpid, ct);

            tempVmId = null; // Now lives on targetNode
            await proxmox.ConvertToTemplateAsync(targetNode, targetNode.NodeName, newVmId, ct);

            replica.ProxmoxTemplateVmId = newVmId;
            replica.Status = TemplateReplicaStatus.Synced;
            replica.ForceReplace = false;
            replica.LastError = null;
            replica.SyncedAtUtc = DateTime.UtcNow;
            replica.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);

            _logger.LogInformation("Synced OS template '{Template}' (#{Master}) to node {Node} as #{ReplicaId}",
                template.Name, template.ProxmoxTemplateVmId, targetNode.NodeName, newVmId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Template sync failed for '{Template}' -> node {Node}", template.Name, targetNode.NodeName);

            if (tempVmId.HasValue && !string.IsNullOrWhiteSpace(sourceNodeName))
            {
                try
                {
                    await proxmox.DeleteVmOnNodeAsync(targetNode, sourceNodeName, tempVmId.Value, ct);
                }
                catch { }
            }

            replica.Status = TemplateReplicaStatus.Failed;
            replica.ForceReplace = false;
            replica.LastError = ex.Message;
            replica.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
    }

    private static string SanitizeProxmoxName(string raw)
    {
        var s = NonAlphaNumRegex().Replace(raw.ToLowerInvariant(), "-").Trim('-');
        if (s.Length > 60) s = s[..60].TrimEnd('-');
        return string.IsNullOrWhiteSpace(s) ? "template-replica" : s;
    }

    [GeneratedRegex(@"[^a-z0-9\-]+")]
    private static partial Regex NonAlphaNumRegex();
}
