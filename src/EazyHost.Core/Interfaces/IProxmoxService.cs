using System.Net.WebSockets;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Models;

namespace EazyHost.Core.Interfaces;

public interface IProxmoxService
{
    Task<ProxmoxNodeStatus> TestConnectionAsync(ProxmoxNode node, CancellationToken ct = default);
    Task<int> GetNextAvailableVmIdAsync(ProxmoxNode node, CancellationToken ct = default);
    Task<int> GetNextAvailableTemplateVmIdAsync(ProxmoxNode node, int rangeStart = 9000, int rangeEnd = 9999, CancellationToken ct = default);
    Task<string?> FindVmNodeAsync(ProxmoxNode node, int vmId, CancellationToken ct = default);
    Task<string> CloneTemplateAsync(ProxmoxNode node, int templateVmId, int newVmId, string name, CancellationToken ct = default);
    Task<string> CloneTemplateOnNodeAsync(ProxmoxNode node, string sourceNodeName, int templateVmId, int newVmId, string name, string? storage = null, CancellationToken ct = default);
    Task<string> MigrateVmAsync(ProxmoxNode node, string sourceNodeName, int vmId, string targetNodeName, bool online, string? targetStorage = null, bool withLocalDisks = true, CancellationToken ct = default);
    Task ConvertToTemplateAsync(ProxmoxNode node, string nodeName, int vmId, CancellationToken ct = default);
    Task<string> DeleteVmOnNodeAsync(ProxmoxNode node, string nodeName, int vmId, CancellationToken ct = default);
    Task ConfigureVmAsync(ProxmoxNode node, int vmId, int cpuCores, int memoryMb, string ipCidr, string gateway, string rootUser, string? rootPassword, string? sshPublicKey, string? description = null, OsFamily osFamily = OsFamily.Linux, CancellationToken ct = default);
    Task ResizeDiskAsync(ProxmoxNode node, int vmId, string diskName, int sizeGb, CancellationToken ct = default);
    Task<string> PowerActionAsync(ProxmoxNode node, int vmId, VmPowerAction action, CancellationToken ct = default);
    Task<string> DeleteVmAsync(ProxmoxNode node, int vmId, CancellationToken ct = default);
    Task WaitForTaskAsync(ProxmoxNode node, string upid, CancellationToken ct = default);
    Task<ProxmoxVmStats> GetVmStatsAsync(ProxmoxNode node, int vmId, CancellationToken ct = default);
    Task<ProxmoxConsoleTicket> CreateVncTicketAsync(ProxmoxNode node, int vmId, CancellationToken ct = default);
    Task<ClientWebSocket> ConnectVncWebSocketAsync(ProxmoxNode node, int vmId, ProxmoxConsoleTicket ticket, CancellationToken ct = default);
    Task<List<ProxmoxClusterVmInfo>> ListClusterVmsAsync(ProxmoxNode node, CancellationToken ct = default);
    Task<ProxmoxVmHardwareConfig> GetVmHardwareConfigAsync(ProxmoxNode node, int vmId, CancellationToken ct = default);
    Task UpdateVmConfigAsync(ProxmoxNode node, int vmId, Dictionary<string, string> parameters, CancellationToken ct = default);
    Task ResizeDiskByDeltaAsync(ProxmoxNode node, int vmId, string diskName, int addGb, CancellationToken ct = default);
    Task<string> AddDiskAsync(ProxmoxNode node, int vmId, ProxmoxAddDiskRequest request, CancellationToken ct = default);
    Task<List<ProxmoxVmSnapshotInfo>> ListSnapshotsAsync(ProxmoxNode node, int vmId, CancellationToken ct = default);
    Task<string> CreateSnapshotAsync(ProxmoxNode node, int vmId, string name, string? description, bool includeRam, CancellationToken ct = default);
    Task<string> RollbackSnapshotAsync(ProxmoxNode node, int vmId, string snapshotName, CancellationToken ct = default);
    Task<string> DeleteSnapshotAsync(ProxmoxNode node, int vmId, string snapshotName, CancellationToken ct = default);
    Task<List<ProxmoxBackupStorageInfo>> ListBackupStoragesAsync(ProxmoxNode node, CancellationToken ct = default);
    Task<List<ProxmoxVmBackupInfo>> ListVmBackupsAsync(ProxmoxNode node, int vmId, CancellationToken ct = default);
    Task<string> CreateBackupAsync(ProxmoxNode node, int vmId, string storage, string mode = "snapshot", string? notes = null, CancellationToken ct = default);
    Task<string> RestoreBackupAsync(ProxmoxNode node, int vmId, string backupVolId, string? targetStorage = null, CancellationToken ct = default);
    Task<ProxmoxDiskSmartInfo> GetDiskSmartAsync(ProxmoxNode node, string diskPath, CancellationToken ct = default);
    Task<ProxmoxNodeBuildResources> GetNodeBuildResourcesAsync(ProxmoxNode node, CancellationToken ct = default);
    Task<string> DownloadIsoFromUrlAsync(ProxmoxNode node, string storage, string url, string filename, CancellationToken ct = default);
    Task<ProxmoxTaskStatusInfo> GetTaskStatusAsync(ProxmoxNode node, string upid, CancellationToken ct = default);
    Task<string> CreateTemplateBuilderVmAsync(ProxmoxNode node, ProxmoxCreateBuilderVmRequest request, CancellationToken ct = default);
    Task FinalizeBuilderVmToTemplateAsync(ProxmoxNode node, int vmId, string? cloudInitStorage, bool attachCloudInitDrive, CancellationToken ct = default);
}
