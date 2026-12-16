using System.Collections.Concurrent;
using System.Net.WebSockets;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using Microsoft.Extensions.Logging;

namespace EazyHost.Infrastructure.Services;

public class MockProxmoxService : IProxmoxService
{
    private readonly ILogger<MockProxmoxService> _logger;
    private static readonly ConcurrentDictionary<int, string> VmStates = new();
    private static int _nextVmId = 200;

    public MockProxmoxService(ILogger<MockProxmoxService> logger)
    {
        _logger = logger;
    }

    public Task<ProxmoxNodeStatus> TestConnectionAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        _logger.LogInformation("[MockProxmox] Testing connection to {Host}:{Port} ({Node})", node.Host, node.Port, node.NodeName);
        return Task.FromResult(new ProxmoxNodeStatus
        {
            IsOnline = true,
            Version = "8.3.0 (Mock Mode)",
            CpuUsagePercent = 14.5,
            MemoryUsedBytes = 12L * 1024 * 1024 * 1024,
            MemoryTotalBytes = 64L * 1024 * 1024 * 1024,
            UptimeSeconds = 86400 * 18
        });
    }

    public Task<int> GetNextAvailableVmIdAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        var id = Interlocked.Increment(ref _nextVmId);
        if (id < node.VmIdStart) id = node.VmIdStart;
        return Task.FromResult(id);
    }

    public Task<int> GetNextAvailableTemplateVmIdAsync(ProxmoxNode node, int rangeStart = 9000, int rangeEnd = 9999, CancellationToken ct = default)
        => Task.FromResult(Random.Shared.Next(rangeStart, rangeEnd));

    public Task<string?> FindVmNodeAsync(ProxmoxNode node, int vmId, CancellationToken ct = default)
        => Task.FromResult<string?>(node.NodeName);

    public async Task<string> CloneTemplateAsync(ProxmoxNode node, int templateVmId, int newVmId, string name, CancellationToken ct = default)
    {
        _logger.LogInformation("[MockProxmox] Cloning template {TemplateId} -> VM {VmId} ({Name})", templateVmId, newVmId, name);
        await Task.Delay(1200, ct);
        VmStates[newVmId] = "stopped";
        return $"UPID:{node.NodeName}:00001234:0000ABCD:67890000:qmclone:{newVmId}:root@pam:";
    }

    public Task<string> CloneTemplateOnNodeAsync(ProxmoxNode node, string sourceNodeName, int templateVmId, int newVmId, string name, string? storage = null, CancellationToken ct = default)
        => CloneTemplateAsync(node, templateVmId, newVmId, name, ct);

    public async Task<string> MigrateVmAsync(ProxmoxNode node, string sourceNodeName, int vmId, string targetNodeName, bool online, string? targetStorage = null, bool withLocalDisks = true, CancellationToken ct = default)
    {
        _logger.LogInformation("[MockProxmox] Migrating VM {VmId} from {Src} -> {Dst} (online={Online})", vmId, sourceNodeName, targetNodeName, online);
        await Task.Delay(800, ct);
        return $"UPID:{sourceNodeName}:00001237:0000ABD0:67890003:qmigrate:{vmId}:root@pam:";
    }

    public Task ConvertToTemplateAsync(ProxmoxNode node, string nodeName, int vmId, CancellationToken ct = default)
    {
        _logger.LogInformation("[MockProxmox] Converting VM {VmId} on {Node} to template", vmId, nodeName);
        return Task.CompletedTask;
    }

    public Task<string> DeleteVmOnNodeAsync(ProxmoxNode node, string nodeName, int vmId, CancellationToken ct = default)
        => DeleteVmAsync(node, vmId, ct);

    public async Task ConfigureVmAsync(ProxmoxNode node, int vmId, int cpuCores, int memoryMb, string ipCidr, string gateway, string rootUser, string? rootPassword, string? sshPublicKey, string? description = null, OsFamily osFamily = OsFamily.Linux, CancellationToken ct = default)
    {
        _logger.LogInformation("[MockProxmox] Configuring {OsFamily} VM {VmId}: {Cores} vCPU, {Mem}MB RAM, IP={Ip}, GW={Gw}", osFamily, vmId, cpuCores, memoryMb, ipCidr, gateway);
        await Task.Delay(600, ct);
    }

    public async Task ResizeDiskAsync(ProxmoxNode node, int vmId, string diskName, int sizeGb, CancellationToken ct = default)
    {
        _logger.LogInformation("[MockProxmox] Resizing VM {VmId} disk {Disk} to {Size}G", vmId, diskName, sizeGb);
        await Task.Delay(500, ct);
    }

    public async Task<string> PowerActionAsync(ProxmoxNode node, int vmId, VmPowerAction action, CancellationToken ct = default)
    {
        _logger.LogInformation("[MockProxmox] Power action {Action} on VM {VmId}", action, vmId);
        await Task.Delay(400, ct);

        VmStates[vmId] = action switch
        {
            VmPowerAction.Start or VmPowerAction.Reboot => "running",
            VmPowerAction.Stop or VmPowerAction.Shutdown => "stopped",
            _ => "running"
        };

        return $"UPID:{node.NodeName}:00001235:0000ABCE:67890001:qm{action.ToString().ToLowerInvariant()}:{vmId}:root@pam:";
    }

    public async Task<string> DeleteVmAsync(ProxmoxNode node, int vmId, CancellationToken ct = default)
    {
        _logger.LogInformation("[MockProxmox] Deleting VM {VmId}", vmId);
        await Task.Delay(800, ct);
        VmStates.TryRemove(vmId, out _);
        return $"UPID:{node.NodeName}:00001236:0000ABCF:67890002:qmdestroy:{vmId}:root@pam:";
    }

    public async Task WaitForTaskAsync(ProxmoxNode node, string upid, CancellationToken ct = default)
    {
        await Task.Delay(400, ct);
    }

    public Task<ProxmoxVmStats> GetVmStatsAsync(ProxmoxNode node, int vmId, CancellationToken ct = default)
    {
        var state = VmStates.GetValueOrDefault(vmId, "running");
        var isRunning = state == "running";
        var rnd = Random.Shared;

        return Task.FromResult(new ProxmoxVmStats
        {
            Status = state,
            CpuUsagePercent = isRunning ? Math.Round(3.0 + rnd.NextDouble() * 22.0, 1) : 0,
            MemoryUsedBytes = isRunning ? (long)(1.2 * 1024 * 1024 * 1024) + rnd.Next(0, 300 * 1024 * 1024) : 0,
            MemoryMaxBytes = 4L * 1024 * 1024 * 1024,
            DiskUsedBytes = 8L * 1024 * 1024 * 1024,
            DiskMaxBytes = 50L * 1024 * 1024 * 1024,
            NetInBytes = isRunning ? 150_000_000 + rnd.Next(0, 5_000_000) : 0,
            NetOutBytes = isRunning ? 85_000_000 + rnd.Next(0, 5_000_000) : 0,
            UptimeSeconds = isRunning ? 3600 * 12 + rnd.Next(0, 300) : 0
        });
    }

    public Task<ProxmoxConsoleTicket> CreateVncTicketAsync(ProxmoxNode node, int vmId, CancellationToken ct = default)
    {
        return Task.FromResult(new ProxmoxConsoleTicket
        {
            Ticket = $"MOCK-VNC-TICKET-{vmId}-{Guid.NewGuid():N}",
            Port = 5900,
            User = "root@pam",
            Upid = $"UPID:{node.NodeName}:mock:vncproxy:{vmId}"
        });
    }

    public Task<ClientWebSocket> ConnectVncWebSocketAsync(ProxmoxNode node, int vmId, ProxmoxConsoleTicket ticket, CancellationToken ct = default)
    {
        throw new NotSupportedException("Live VNC WebSocket requires UseMockProxmox=false with a real Proxmox node.");
    }

    public Task<List<ProxmoxClusterVmInfo>> ListClusterVmsAsync(ProxmoxNode node, CancellationToken ct = default)
    {
        return Task.FromResult(new List<ProxmoxClusterVmInfo>());
    }

    public Task<ProxmoxVmHardwareConfig> GetVmHardwareConfigAsync(ProxmoxNode node, int vmId, CancellationToken ct = default)
    {
        return Task.FromResult(new ProxmoxVmHardwareConfig
        {
            Sockets = 1,
            Cores = 2,
            CpuType = "x86-64-v2-AES",
            MemoryMb = 4096,
            BalloonMb = 2048,
            StartOnBoot = true,
            QemuAgentEnabled = true,
            Disks = new List<ProxmoxVmDiskInfo>
            {
                new() { Key = "scsi0", Storage = node.StoragePool, Volume = $"vm-{vmId}-disk-0", Size = "50G" }
            },
            Nics = new List<ProxmoxVmNicInfo>
            {
                new() { Key = "net0", Model = "virtio", MacAddress = "BC:24:11:00:00:01", Bridge = node.BridgeName }
            },
            CdRom = new ProxmoxVmCdRomInfo { Key = "ide2", Media = "none" },
            AvailableStorages = new List<string> { node.StoragePool },
            AvailableBridges = new List<string> { node.BridgeName },
            AvailableIsos = new List<string> { "local:iso/ubuntu-24.04-live-server-amd64.iso" }
        });
    }

    public Task UpdateVmConfigAsync(ProxmoxNode node, int vmId, Dictionary<string, string> parameters, CancellationToken ct = default)
    {
        _logger.LogInformation("[MockProxmox] Updating VM {VmId} config: {Keys}", vmId, string.Join(", ", parameters.Keys));
        return Task.CompletedTask;
    }

    public Task ResizeDiskByDeltaAsync(ProxmoxNode node, int vmId, string diskName, int addGb, CancellationToken ct = default)
    {
        _logger.LogInformation("[MockProxmox] Expanding VM {VmId} disk {Disk} by +{AddGb}G", vmId, diskName, addGb);
        return Task.CompletedTask;
    }

    public Task<string> AddDiskAsync(ProxmoxNode node, int vmId, ProxmoxAddDiskRequest request, CancellationToken ct = default)
    {
        _logger.LogInformation("[MockProxmox] Adding {Size}G disk on {Storage} to VM {VmId}", request.SizeGb, request.Storage, vmId);
        return Task.FromResult($"{request.Bus}1");
    }

    public Task<List<ProxmoxVmSnapshotInfo>> ListSnapshotsAsync(ProxmoxNode node, int vmId, CancellationToken ct = default) =>
        Task.FromResult(new List<ProxmoxVmSnapshotInfo>());

    public Task<string> CreateSnapshotAsync(ProxmoxNode node, int vmId, string name, string? description, bool includeRam, CancellationToken ct = default) =>
        Task.FromResult($"UPID:{node.NodeName}:mock:qmsnapshot:{vmId}");

    public Task<string> RollbackSnapshotAsync(ProxmoxNode node, int vmId, string snapshotName, CancellationToken ct = default) =>
        Task.FromResult($"UPID:{node.NodeName}:mock:qmrollback:{vmId}");

    public Task<string> DeleteSnapshotAsync(ProxmoxNode node, int vmId, string snapshotName, CancellationToken ct = default) =>
        Task.FromResult($"UPID:{node.NodeName}:mock:qmdelsnapshot:{vmId}");

    public Task<List<ProxmoxBackupStorageInfo>> ListBackupStoragesAsync(ProxmoxNode node, CancellationToken ct = default) =>
        Task.FromResult(new List<ProxmoxBackupStorageInfo> { new() { Storage = "PBS01", Type = "pbs", AvailBytes = 500L * 1024 * 1024 * 1024, TotalBytes = 1000L * 1024 * 1024 * 1024 } });

    public Task<List<ProxmoxVmBackupInfo>> ListVmBackupsAsync(ProxmoxNode node, int vmId, CancellationToken ct = default) =>
        Task.FromResult(new List<ProxmoxVmBackupInfo>());

    public Task<string> CreateBackupAsync(ProxmoxNode node, int vmId, string storage, string mode = "snapshot", string? notes = null, CancellationToken ct = default) =>
        Task.FromResult($"UPID:{node.NodeName}:mock:vzdump:{vmId}");

    public Task<string> RestoreBackupAsync(ProxmoxNode node, int vmId, string backupVolId, string? targetStorage = null, CancellationToken ct = default) =>
        Task.FromResult($"UPID:{node.NodeName}:mock:qmrestore:{vmId}");

    public Task<ProxmoxDiskSmartInfo> GetDiskSmartAsync(ProxmoxNode node, string diskPath, CancellationToken ct = default) =>
        Task.FromResult(new ProxmoxDiskSmartInfo
        {
            Disk = diskPath,
            Health = "PASSED",
            Type = "ata",
            Attributes = new List<ProxmoxSmartAttribute>
            {
                new() { Id = "5", Name = "Reallocated_Sector_Ct", Value = "100", Worst = "100", Threshold = "10", Raw = "0" },
                new() { Id = "194", Name = "Temperature_Celsius", Value = "66", Worst = "55", Threshold = "0", Raw = "34" }
            }
        });

    public Task<ProxmoxNodeBuildResources> GetNodeBuildResourcesAsync(ProxmoxNode node, CancellationToken ct = default) =>
        Task.FromResult(new ProxmoxNodeBuildResources
        {
            NodeId = node.Id,
            NodeName = node.NodeName,
            SuggestedVmId = 9020,
            IsoStorages = new List<ProxmoxStorageInfo>
            {
                new() { Storage = "local", Type = "dir", Content = "iso,vztmpl", Active = true, AvailBytes = 100L * 1024 * 1024 * 1024, TotalBytes = 200L * 1024 * 1024 * 1024 }
            },
            ImageStorages = new List<ProxmoxStorageInfo>
            {
                new() { Storage = node.StoragePool, Type = "lvmthin", Content = "images,rootdir", Active = true, AvailBytes = 500L * 1024 * 1024 * 1024, TotalBytes = 1000L * 1024 * 1024 * 1024 }
            },
            Bridges = new List<string> { node.BridgeName },
            Isos = new List<ProxmoxIsoInfo>
            {
                new() { VolId = "local:iso/virtio-win.iso", Storage = "local", Filename = "virtio-win.iso", SizeBytes = 700L * 1024 * 1024 }
            }
        });

    public Task<string> DownloadIsoFromUrlAsync(ProxmoxNode node, string storage, string url, string filename, CancellationToken ct = default)
    {
        _logger.LogInformation("[MockProxmox] Downloading ISO {Filename} from {Url} to {Storage}", filename, url, storage);
        return Task.FromResult($"UPID:{node.NodeName}:mock:download:{filename}");
    }

    public Task<ProxmoxTaskStatusInfo> GetTaskStatusAsync(ProxmoxNode node, string upid, CancellationToken ct = default) =>
        Task.FromResult(new ProxmoxTaskStatusInfo
        {
            Upid = upid,
            Status = "stopped",
            ExitStatus = "OK",
            LogTail = "TASK OK"
        });

    public Task<string> CreateTemplateBuilderVmAsync(ProxmoxNode node, ProxmoxCreateBuilderVmRequest request, CancellationToken ct = default)
    {
        _logger.LogInformation("[MockProxmox] Creating template builder VM {VmId} ({Name}) with ISO {Iso}", request.VmId, request.Name, request.IsoVolume);
        VmStates[request.VmId] = "stopped";
        return Task.FromResult($"UPID:{node.NodeName}:mock:qmcreate:{request.VmId}");
    }

    public Task FinalizeBuilderVmToTemplateAsync(ProxmoxNode node, int vmId, string? cloudInitStorage, bool attachCloudInitDrive, CancellationToken ct = default)
    {
        _logger.LogInformation("[MockProxmox] Finalizing builder VM {VmId} to template (cloudInit={CloudInit})", vmId, attachCloudInitDrive);
        VmStates.TryRemove(vmId, out _);
        return Task.CompletedTask;
    }
}
