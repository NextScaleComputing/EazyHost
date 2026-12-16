using System.Text.RegularExpressions;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EazyHost.Infrastructure.Services;

public class TemplateBuilderService : ITemplateBuilderService
{
    public const string VirtIoIsoUrl = "https://fedorapeople.org/groups/virt/virtio-win/direct-downloads/stable-virtio/virtio-win.iso";
    public const string VirtIoIsoFilename = "virtio-win.iso";
    public const int BuilderVmIdMin = 9000;
    public const int BuilderVmIdMax = 9999;

    private readonly EazyHostDbContext _db;
    private readonly IProxmoxService _proxmox;
    private readonly ITemplateSyncService _templateSync;
    private readonly ILogger<TemplateBuilderService> _logger;

    public TemplateBuilderService(
        EazyHostDbContext db,
        IProxmoxService proxmox,
        ITemplateSyncService templateSync,
        ILogger<TemplateBuilderService> logger)
    {
        _db = db;
        _proxmox = proxmox;
        _templateSync = templateSync;
        _logger = logger;
    }

    public async Task<ServiceResult<ProxmoxNodeBuildResources>> GetNodeResourcesAsync(Guid nodeId, CancellationToken ct = default)
    {
        var node = await FindProxmoxNodeAsync(nodeId, ct);
        if (node == null) return ServiceResult<ProxmoxNodeBuildResources>.Fail("Proxmox node not found.");

        try
        {
            var res = await _proxmox.GetNodeBuildResourcesAsync(node, ct);
            return ServiceResult<ProxmoxNodeBuildResources>.Ok(res);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to query build resources for Proxmox node {Node}", node.NodeName);
            return ServiceResult<ProxmoxNodeBuildResources>.Fail(ex.Message);
        }
    }

    public async Task<ServiceResult<string>> StartIsoDownloadAsync(Guid nodeId, string storage, string url, string filename, CancellationToken ct = default)
    {
        var node = await FindProxmoxNodeAsync(nodeId, ct);
        if (node == null) return ServiceResult<string>.Fail("Proxmox node not found.");
        if (string.IsNullOrWhiteSpace(storage)) return ServiceResult<string>.Fail("ISO storage is required.");

        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var parsedUri) ||
            (parsedUri.Scheme != Uri.UriSchemeHttp && parsedUri.Scheme != Uri.UriSchemeHttps))
        {
            return ServiceResult<string>.Fail("A valid http:// or https:// ISO URL is required.");
        }

        var safeFilename = SanitizeIsoFilename(filename);
        if (string.IsNullOrWhiteSpace(safeFilename))
            return ServiceResult<string>.Fail("ISO filename is required (e.g. windows-server-2025.iso).");

        try
        {
            var upid = await _proxmox.DownloadIsoFromUrlAsync(node, storage.Trim(), parsedUri.ToString(), safeFilename, ct);
            return ServiceResult<string>.Ok(upid);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to start ISO download {Filename} on {Node}/{Storage}", safeFilename, node.NodeName, storage);
            return ServiceResult<string>.Fail(ex.Message);
        }
    }

    public Task<ServiceResult<string>> StartVirtIoIsoDownloadAsync(Guid nodeId, string storage, CancellationToken ct = default)
        => StartIsoDownloadAsync(nodeId, storage, VirtIoIsoUrl, VirtIoIsoFilename, ct);

    public async Task<ServiceResult<ProxmoxTaskStatusInfo>> GetTaskStatusAsync(Guid nodeId, string upid, CancellationToken ct = default)
    {
        var node = await FindProxmoxNodeAsync(nodeId, ct);
        if (node == null) return ServiceResult<ProxmoxTaskStatusInfo>.Fail("Proxmox node not found.");
        if (string.IsNullOrWhiteSpace(upid)) return ServiceResult<ProxmoxTaskStatusInfo>.Fail("Task UPID is required.");

        try
        {
            var status = await _proxmox.GetTaskStatusAsync(node, upid, ct);
            return ServiceResult<ProxmoxTaskStatusInfo>.Ok(status);
        }
        catch (Exception ex)
        {
            return ServiceResult<ProxmoxTaskStatusInfo>.Fail(ex.Message);
        }
    }

    public async Task<ServiceResult<ProxmoxBuilderVmSummary>> CreateBuilderVmAsync(
        Guid nodeId,
        ProxmoxCreateBuilderVmRequest request,
        bool startImmediately = true,
        CancellationToken ct = default)
    {
        var node = await FindProxmoxNodeAsync(nodeId, ct);
        if (node == null) return ServiceResult<ProxmoxBuilderVmSummary>.Fail("Proxmox node not found.");
        if (string.IsNullOrWhiteSpace(request.IsoVolume)) return ServiceResult<ProxmoxBuilderVmSummary>.Fail("Please select an ISO image.");

        request.Name = SanitizeProxmoxVmName(request.Name, request.OsFamily == OsFamily.Windows ? "win-template-builder" : "linux-template-builder");
        if (request.VmId < BuilderVmIdMin || request.VmId > BuilderVmIdMax)
            request.VmId = await _proxmox.GetNextAvailableTemplateVmIdAsync(node, BuilderVmIdMin, BuilderVmIdMax, ct);

        try
        {
            var createUpid = await _proxmox.CreateTemplateBuilderVmAsync(node, request, ct);
            if (!string.IsNullOrWhiteSpace(createUpid))
                await _proxmox.WaitForTaskAsync(node, createUpid, ct);

            var status = "stopped";
            if (startImmediately)
            {
                var startUpid = await _proxmox.PowerActionAsync(node, request.VmId, VmPowerAction.Start, ct);
                if (!string.IsNullOrWhiteSpace(startUpid))
                    await _proxmox.WaitForTaskAsync(node, startUpid, ct);
                status = "running";
            }

            return ServiceResult<ProxmoxBuilderVmSummary>.Ok(new ProxmoxBuilderVmSummary
            {
                NodeId = node.Id,
                NodeName = node.NodeName,
                ClusterId = node.ProxmoxClusterId ?? Guid.Empty,
                ClusterName = node.ProxmoxCluster?.Name ?? "Proxmox",
                VmId = request.VmId,
                Name = request.Name,
                Status = status,
                MaxCpu = Math.Max(1, request.CpuCores),
                MaxMemBytes = Math.Max(512, request.MemoryMb) * 1024L * 1024L,
                MaxDiskBytes = Math.Max(10, request.DiskGb) * 1024L * 1024L * 1024L
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create template builder VM {VmId} on {Node}", request.VmId, node.NodeName);
            return ServiceResult<ProxmoxBuilderVmSummary>.Fail(ex.Message);
        }
    }

    public async Task<ServiceResult<List<ProxmoxBuilderVmSummary>>> ListActiveBuilderVmsAsync(CancellationToken ct = default)
    {
        var nodes = await _db.ProxmoxNodes
            .Include(n => n.ProxmoxCluster)
            .Where(n => n.IsActive && n.HypervisorType == HypervisorType.Proxmox && n.ProxmoxClusterId != null)
            .OrderBy(n => n.ProxmoxClusterId)
            .ThenBy(n => n.NodeName)
            .ToListAsync(ct);

        var results = new List<ProxmoxBuilderVmSummary>();
        foreach (var clusterGroup in nodes.GroupBy(n => n.ProxmoxClusterId!.Value))
        {
            var anchor = clusterGroup.First();
            var nodeByName = clusterGroup.ToDictionary(n => n.NodeName, StringComparer.OrdinalIgnoreCase);

            try
            {
                var clusterVms = await _proxmox.ListClusterVmsAsync(anchor, ct);
                foreach (var vm in clusterVms.Where(v =>
                    !v.IsTemplate &&
                    v.Type.Equals("qemu", StringComparison.OrdinalIgnoreCase) &&
                    v.VmId >= BuilderVmIdMin &&
                    v.VmId <= BuilderVmIdMax))
                {
                    var matchedNode = nodeByName.TryGetValue(vm.NodeName, out var n) ? n : anchor;
                    results.Add(new ProxmoxBuilderVmSummary
                    {
                        NodeId = matchedNode.Id,
                        NodeName = vm.NodeName,
                        ClusterId = clusterGroup.Key,
                        ClusterName = anchor.ProxmoxCluster?.Name ?? "Proxmox",
                        VmId = vm.VmId,
                        Name = vm.Name,
                        Status = vm.Status,
                        MaxCpu = vm.MaxCpu,
                        MaxMemBytes = vm.MaxMemBytes,
                        MaxDiskBytes = vm.MaxDiskBytes
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not list builder VMs for cluster {Cluster}", anchor.ProxmoxCluster?.Name);
            }
        }

        return ServiceResult<List<ProxmoxBuilderVmSummary>>.Ok(results.OrderBy(r => r.VmId).ToList());
    }

    public async Task<ServiceResult> PowerActionBuilderVmAsync(Guid nodeId, int vmId, VmPowerAction action, CancellationToken ct = default)
    {
        var node = await FindProxmoxNodeAsync(nodeId, ct);
        if (node == null) return ServiceResult.Fail("Proxmox node not found.");
        if (vmId < BuilderVmIdMin || vmId > BuilderVmIdMax)
            return ServiceResult.Fail($"Builder VM actions are restricted to template VMID range {BuilderVmIdMin}-{BuilderVmIdMax}.");

        try
        {
            var upid = await _proxmox.PowerActionAsync(node, vmId, action, ct);
            if (!string.IsNullOrWhiteSpace(upid))
                await _proxmox.WaitForTaskAsync(node, upid, ct);
            return ServiceResult.Ok();
        }
        catch (Exception ex)
        {
            return ServiceResult.Fail(ex.Message);
        }
    }

    public async Task<ServiceResult> DeleteBuilderVmAsync(Guid nodeId, int vmId, CancellationToken ct = default)
    {
        var node = await FindProxmoxNodeAsync(nodeId, ct);
        if (node == null) return ServiceResult.Fail("Proxmox node not found.");
        if (vmId < BuilderVmIdMin || vmId > BuilderVmIdMax)
            return ServiceResult.Fail($"Builder VM deletion is restricted to template VMID range {BuilderVmIdMin}-{BuilderVmIdMax}.");

        try
        {
            var upid = await _proxmox.DeleteVmAsync(node, vmId, ct);
            if (!string.IsNullOrWhiteSpace(upid))
                await _proxmox.WaitForTaskAsync(node, upid, ct);
            return ServiceResult.Ok();
        }
        catch (Exception ex)
        {
            return ServiceResult.Fail(ex.Message);
        }
    }

    public async Task<ServiceResult<OsTemplate>> FinalizeBuilderVmAsync(FinalizeBuilderVmRequest request, CancellationToken ct = default)
    {
        var node = await FindProxmoxNodeAsync(request.NodeId, ct);
        if (node == null || !node.ProxmoxClusterId.HasValue)
            return ServiceResult<OsTemplate>.Fail("Proxmox node not found.");

        if (request.VmId < BuilderVmIdMin || request.VmId > BuilderVmIdMax)
            return ServiceResult<OsTemplate>.Fail($"VMID must be within {BuilderVmIdMin}-{BuilderVmIdMax}.");

        if (string.IsNullOrWhiteSpace(request.Name))
            return ServiceResult<OsTemplate>.Fail("Template Name is required.");

        var slug = NormalizeSlug(string.IsNullOrWhiteSpace(request.Slug) ? request.Name : request.Slug);
        if (string.IsNullOrWhiteSpace(slug))
            return ServiceResult<OsTemplate>.Fail("Template Slug is required.");

        if (await _db.OsTemplates.AnyAsync(t => t.ProxmoxClusterId == node.ProxmoxClusterId && t.Slug == slug, ct))
            return ServiceResult<OsTemplate>.Fail($"A template with slug '{slug}' already exists in this cluster.");

        try
        {
            await _proxmox.FinalizeBuilderVmToTemplateAsync(node, request.VmId, node.StoragePool, request.AttachCloudInitDrive, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to finalize builder VM {VmId} on {Node}", request.VmId, node.NodeName);
            return ServiceResult<OsTemplate>.Fail(ex.Message);
        }

        var now = DateTime.UtcNow;
        var template = new OsTemplate
        {
            ProxmoxClusterId = node.ProxmoxClusterId.Value,
            Name = request.Name.Trim(),
            Slug = slug,
            Description = request.Description?.Trim() ?? string.Empty,
            ProxmoxTemplateVmId = request.VmId,
            DefaultUsername = string.IsNullOrWhiteSpace(request.DefaultUsername)
                ? (request.OsFamily == OsFamily.Windows ? "Administrator" : "ubuntu")
                : request.DefaultUsername.Trim(),
            IconKey = request.OsFamily == OsFamily.Windows ? "windows" : "linux",
            OsFamily = request.OsFamily,
            OsVersion = string.IsNullOrWhiteSpace(request.OsVersion) ? null : request.OsVersion.Trim(),
            Edition = string.IsNullOrWhiteSpace(request.Edition) ? null : request.Edition.Trim(),
            ProvisioningMethod = request.ProvisioningMethod,
            MinCpuCores = Math.Max(1, request.MinCpuCores),
            MinMemoryMb = Math.Max(128, request.MinMemoryMb),
            MinDiskGb = Math.Max(1, request.MinDiskGb),
            LicenseMonthlyPrice = Math.Max(0m, request.LicenseMonthlyPrice),
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.OsTemplates.Add(template);
        await _db.SaveChangesAsync(ct);

        if (request.QueueClusterSync)
        {
            try
            {
                await _templateSync.QueueSyncAsync(template.Id, forceReplace: false, targetNodeId: null, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Template {TemplateId} created, but queuing cluster sync failed.", template.Id);
            }
        }

        return ServiceResult<OsTemplate>.Ok(template);
    }

    public async Task<ServiceResult<List<ProxmoxTemplateImportCandidate>>> DiscoverProxmoxTemplatesAsync(Guid clusterId, CancellationToken ct = default)
    {
        var nodes = await _db.ProxmoxNodes
            .Include(n => n.ProxmoxCluster)
            .Where(n => n.IsActive && n.HypervisorType == HypervisorType.Proxmox && n.ProxmoxClusterId == clusterId)
            .OrderBy(n => n.NodeName)
            .ToListAsync(ct);

        if (nodes.Count == 0)
            return ServiceResult<List<ProxmoxTemplateImportCandidate>>.Fail("No active Proxmox nodes found in this cluster.");

        var anchor = nodes[0];
        var nodeByName = nodes.ToDictionary(n => n.NodeName, StringComparer.OrdinalIgnoreCase);

        var registeredVmIds = (await _db.OsTemplates
                .Where(t => t.ProxmoxClusterId == clusterId)
                .Select(t => t.ProxmoxTemplateVmId)
                .ToListAsync(ct))
            .ToHashSet();

        var replicaVmIds = (await _db.OsTemplateNodeReplicas
                .Where(r => r.OsTemplate.ProxmoxClusterId == clusterId && r.ProxmoxTemplateVmId != null)
                .Select(r => r.ProxmoxTemplateVmId!.Value)
                .ToListAsync(ct))
            .ToHashSet();

        registeredVmIds.UnionWith(replicaVmIds);

        try
        {
            var clusterVms = await _proxmox.ListClusterVmsAsync(anchor, ct);
            var candidates = clusterVms
                .Where(v => v.IsTemplate && v.Type.Equals("qemu", StringComparison.OrdinalIgnoreCase))
                .OrderBy(v => v.VmId)
                .Select(v =>
                {
                    var (osFamily, provMethod, defaultUser) = InferOsDefaults(v.Name);
                    var matchedNode = nodeByName.TryGetValue(v.NodeName, out var n) ? n : anchor;
                    return new ProxmoxTemplateImportCandidate
                    {
                        ClusterId = clusterId,
                        ClusterName = anchor.ProxmoxCluster?.Name ?? "Proxmox",
                        NodeId = matchedNode.Id,
                        NodeName = v.NodeName,
                        VmId = v.VmId,
                        Name = v.Name,
                        MaxCpu = v.MaxCpu,
                        MaxMemBytes = v.MaxMemBytes,
                        MaxDiskBytes = v.MaxDiskBytes,
                        AlreadyRegistered = registeredVmIds.Contains(v.VmId),
                        SuggestedOsFamily = osFamily,
                        SuggestedProvisioningMethod = provMethod,
                        SuggestedDefaultUsername = defaultUser,
                        SuggestedSlug = NormalizeSlug(v.Name)
                    };
                })
                .ToList();

            return ServiceResult<List<ProxmoxTemplateImportCandidate>>.Ok(candidates);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to discover Proxmox templates for cluster {ClusterId}", clusterId);
            return ServiceResult<List<ProxmoxTemplateImportCandidate>>.Fail(ex.Message);
        }
    }

    public async Task<ServiceResult<OsTemplate>> ImportProxmoxTemplateAsync(ImportProxmoxTemplateRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return ServiceResult<OsTemplate>.Fail("Template Name is required.");

        var slug = NormalizeSlug(string.IsNullOrWhiteSpace(request.Slug) ? request.Name : request.Slug);
        if (string.IsNullOrWhiteSpace(slug))
            return ServiceResult<OsTemplate>.Fail("Template Slug is required.");

        if (await _db.OsTemplates.AnyAsync(t => t.ProxmoxClusterId == request.ClusterId && t.Slug == slug, ct))
            return ServiceResult<OsTemplate>.Fail($"A template with slug '{slug}' already exists in this cluster.");

        var now = DateTime.UtcNow;
        var template = new OsTemplate
        {
            ProxmoxClusterId = request.ClusterId,
            Name = request.Name.Trim(),
            Slug = slug,
            Description = request.Description?.Trim() ?? string.Empty,
            ProxmoxTemplateVmId = request.VmId,
            DefaultUsername = string.IsNullOrWhiteSpace(request.DefaultUsername)
                ? (request.OsFamily == OsFamily.Windows ? "Administrator" : "ubuntu")
                : request.DefaultUsername.Trim(),
            IconKey = request.OsFamily == OsFamily.Windows ? "windows" : "linux",
            OsFamily = request.OsFamily,
            OsVersion = string.IsNullOrWhiteSpace(request.OsVersion) ? null : request.OsVersion.Trim(),
            Edition = string.IsNullOrWhiteSpace(request.Edition) ? null : request.Edition.Trim(),
            ProvisioningMethod = request.ProvisioningMethod,
            MinCpuCores = Math.Max(1, request.MinCpuCores),
            MinMemoryMb = Math.Max(128, request.MinMemoryMb),
            MinDiskGb = Math.Max(1, request.MinDiskGb),
            LicenseMonthlyPrice = Math.Max(0m, request.LicenseMonthlyPrice),
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.OsTemplates.Add(template);
        await _db.SaveChangesAsync(ct);
        return ServiceResult<OsTemplate>.Ok(template);
    }

    private Task<ProxmoxNode?> FindProxmoxNodeAsync(Guid nodeId, CancellationToken ct)
        => _db.ProxmoxNodes
            .Include(n => n.ProxmoxCluster)
            .FirstOrDefaultAsync(n => n.Id == nodeId && n.IsActive && n.HypervisorType == HypervisorType.Proxmox, ct);

    public static string SanitizeIsoFilename(string? filename)
    {
        if (string.IsNullOrWhiteSpace(filename)) return string.Empty;
        var trimmed = Path.GetFileName(filename.Trim());
        var cleaned = Regex.Replace(trimmed, @"[^a-zA-Z0-9._-]", "-");
        cleaned = Regex.Replace(cleaned, @"-+", "-").Trim('-');
        if (string.IsNullOrWhiteSpace(cleaned)) return string.Empty;
        if (!cleaned.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))
            cleaned += ".iso";
        return cleaned;
    }

    public static string SanitizeProxmoxVmName(string? name, string fallback)
    {
        if (string.IsNullOrWhiteSpace(name)) return fallback;
        var cleaned = Regex.Replace(name.Trim().ToLowerInvariant(), @"[^a-z0-9.-]", "-");
        cleaned = Regex.Replace(cleaned, @"-+", "-").Trim('-', '.');
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned[..Math.Min(cleaned.Length, 63)];
    }

    public static string NormalizeSlug(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        var cleaned = Regex.Replace(input.Trim().ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        return cleaned[..Math.Min(cleaned.Length, 64)];
    }

    public static (OsFamily Family, TemplateProvisioningMethod Method, string DefaultUser) InferOsDefaults(string? name)
    {
        var lower = (name ?? string.Empty).ToLowerInvariant();
        if (lower.Contains("win"))
            return (OsFamily.Windows, TemplateProvisioningMethod.CloudbaseInit, "Administrator");
        if (lower.Contains("debian"))
            return (OsFamily.Linux, TemplateProvisioningMethod.CloudInit, "debian");
        if (lower.Contains("alma"))
            return (OsFamily.Linux, TemplateProvisioningMethod.CloudInit, "almalinux");
        if (lower.Contains("rocky"))
            return (OsFamily.Linux, TemplateProvisioningMethod.CloudInit, "rocky");
        if (lower.Contains("centos"))
            return (OsFamily.Linux, TemplateProvisioningMethod.CloudInit, "centos");
        return (OsFamily.Linux, TemplateProvisioningMethod.CloudInit, "ubuntu");
    }
}
