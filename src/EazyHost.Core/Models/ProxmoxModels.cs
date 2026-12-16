namespace EazyHost.Core.Models;

public record ServiceResult<T>(bool Success, T? Data = default, string? Error = null)
{
    public static ServiceResult<T> Ok(T data) => new(true, data, null);
    public static ServiceResult<T> Fail(string error) => new(false, default, error);
}

public record ServiceResult(bool Success, string? Error = null)
{
    public static ServiceResult Ok() => new(true, null);
    public static ServiceResult Fail(string error) => new(false, error);
}

public class ProxmoxNodeStatus
{
    public bool IsOnline { get; set; }
    public string? Version { get; set; }
    public string? AgentVersion { get; set; }
    public double CpuUsagePercent { get; set; }
    public int CpuCores { get; set; }
    public string? CpuModel { get; set; }
    public long MemoryUsedBytes { get; set; }
    public long MemoryTotalBytes { get; set; }
    public long RootFsUsedBytes { get; set; }
    public long RootFsTotalBytes { get; set; }
    public long UptimeSeconds { get; set; }
    public string? KernelVersion { get; set; }
    public List<ProxmoxStorageInfo> Storages { get; set; } = new();
    public List<ProxmoxPhysicalDiskInfo> PhysicalDisks { get; set; } = new();
    public string? ErrorMessage { get; set; }
}

public class ProxmoxPhysicalDiskInfo
{
    public string DevPath { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string Used { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Vendor { get; set; } = string.Empty;
    public string Serial { get; set; } = string.Empty;
    public string Health { get; set; } = string.Empty;
    public string Wearout { get; set; } = string.Empty;
    public bool Gpt { get; set; }
    public int? Rpm { get; set; }
}

public class ProxmoxDiskSmartInfo
{
    public string Disk { get; set; } = string.Empty;
    public string Health { get; set; } = "UNKNOWN";
    public string Type { get; set; } = string.Empty;
    public string? Text { get; set; }
    public List<ProxmoxSmartAttribute> Attributes { get; set; } = new();
}

public class ProxmoxSmartAttribute
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Worst { get; set; } = string.Empty;
    public string Threshold { get; set; } = string.Empty;
    public string Raw { get; set; } = string.Empty;
}

public class ProxmoxStorageInfo
{
    public string Storage { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public long UsedBytes { get; set; }
    public long TotalBytes { get; set; }
    public long AvailBytes { get; set; }
    public bool Active { get; set; }
}

public class ProxmoxVmStats
{
    public string Status { get; set; } = "unknown";
    public double CpuUsagePercent { get; set; }
    public long MemoryUsedBytes { get; set; }
    public long MemoryMaxBytes { get; set; }
    public long DiskUsedBytes { get; set; }
    public long DiskMaxBytes { get; set; }
    public long NetInBytes { get; set; }
    public long NetOutBytes { get; set; }
    public long UptimeSeconds { get; set; }
}

public class ProxmoxConsoleTicket
{
    public string Ticket { get; set; } = string.Empty;
    public int Port { get; set; }
    public string User { get; set; } = string.Empty;
    public string? Upid { get; set; }
}

public class VmDeployRequest
{
    public Guid? ClusterId { get; set; }
    public Guid? ProxmoxNodeId { get; set; }
    public Guid? ProjectId { get; set; }
    public Guid? IpGroupId { get; set; }
    public Guid? IpAddressId { get; set; }
    public Guid VmPlanId { get; set; }
    public Guid OsTemplateId { get; set; }
    public string Hostname { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public string? RootUsername { get; set; }
    public string RootPassword { get; set; } = string.Empty;
    public string? SshPublicKey { get; set; }
}

public class VmRebuildRequest
{
    public Guid OsTemplateId { get; set; }
    public string? RootUsername { get; set; }
    public string RootPassword { get; set; } = string.Empty;
    public string? SshPublicKey { get; set; }
}

public class VmMigrateRequest
{
    public Guid TargetNodeId { get; set; }
    public string? TargetStorage { get; set; }
    public bool Online { get; set; } = true;
}

public class ProvisioningPayload
{
    public string? RootPassword { get; set; }
    public string? SshPublicKey { get; set; }
    public string? Notes { get; set; }
    public Guid? NewOsTemplateId { get; set; }
    public string? TriggeredByUserId { get; set; }
    public Guid? TargetNodeId { get; set; }
    public string? TargetStorage { get; set; }
    public bool OnlineMigrate { get; set; } = true;
    public int? PreviousVmStatus { get; set; }
}

public class ProxmoxClusterVmInfo
{
    public int VmId { get; set; }
    public string? ExternalVmId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NodeName { get; set; } = string.Empty;
    public string Type { get; set; } = "qemu";
    public string Status { get; set; } = "stopped";
    public bool IsTemplate { get; set; }
    public int MaxCpu { get; set; }
    public long MaxMemBytes { get; set; }
    public long MaxDiskBytes { get; set; }
}

public class HyperVProvisionRequest
{
    public string Hostname { get; set; } = string.Empty;
    public string TemplateVhdxPath { get; set; } = string.Empty;
    public string StorageRootPath { get; set; } = string.Empty;
    public string SwitchName { get; set; } = string.Empty;
    public int CpuCores { get; set; }
    public int MemoryMb { get; set; }
    public int DiskGb { get; set; }
    public string IpCidr { get; set; } = string.Empty;
    public string Gateway { get; set; } = string.Empty;
    public string RootUsername { get; set; } = "Administrator";
    public string? RootPassword { get; set; }
    public string? SshPublicKey { get; set; }
    public bool RegisterInCluster { get; set; } = true;
}

public class HyperVProvisionResponse
{
    public string VmGuid { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string HostNode { get; set; } = string.Empty;
}

public class ProxmoxVmHardwareConfig
{
    public int Sockets { get; set; } = 1;
    public int Cores { get; set; } = 1;
    public string CpuType { get; set; } = "x86-64-v2-AES";
    public int MemoryMb { get; set; } = 1024;
    public int? BalloonMb { get; set; }
    public bool StartOnBoot { get; set; }
    public bool QemuAgentEnabled { get; set; }
    public string? Bios { get; set; }
    public string? Machine { get; set; }
    public string? ScsiHw { get; set; }
    public List<ProxmoxVmDiskInfo> Disks { get; set; } = new();
    public List<ProxmoxVmNicInfo> Nics { get; set; } = new();
    public ProxmoxVmCdRomInfo CdRom { get; set; } = new();
    public Dictionary<string, string> PendingChanges { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> AvailableStorages { get; set; } = new();
    public List<string> AvailableBridges { get; set; } = new();
    public List<string> AvailableIsos { get; set; } = new();
    public bool HasPendingChanges => PendingChanges.Count > 0;
}

public class ProxmoxVmDiskInfo
{
    public string Key { get; set; } = string.Empty;
    public string Storage { get; set; } = string.Empty;
    public string Volume { get; set; } = string.Empty;
    public string Size { get; set; } = string.Empty;
    public string RawValue { get; set; } = string.Empty;
    public bool IsPending { get; set; }
}

public class ProxmoxVmNicInfo
{
    public string Key { get; set; } = string.Empty;
    public string Model { get; set; } = "virtio";
    public string MacAddress { get; set; } = string.Empty;
    public string Bridge { get; set; } = "vmbr0";
    public int? VlanTag { get; set; }
    public bool Firewall { get; set; }
    public bool LinkDown { get; set; }
    public string RawValue { get; set; } = string.Empty;
    public bool IsPending { get; set; }
}

public class ProxmoxVmCdRomInfo
{
    public string Key { get; set; } = "ide2";
    public string Media { get; set; } = "none";
    public bool IsMounted => !string.IsNullOrWhiteSpace(Media) && !Media.Equals("none", StringComparison.OrdinalIgnoreCase);
    public bool IsPending { get; set; }
}

public class ProxmoxUpdateComputeRequest
{
    public int Sockets { get; set; } = 1;
    public int Cores { get; set; } = 1;
    public string CpuType { get; set; } = "x86-64-v2-AES";
    public int MemoryMb { get; set; } = 1024;
    public int? BalloonMb { get; set; }
    public bool RebootNow { get; set; }
}

public class ProxmoxAddDiskRequest
{
    public string Bus { get; set; } = "scsi";
    public string Storage { get; set; } = string.Empty;
    public int SizeGb { get; set; } = 20;
    public bool Discard { get; set; } = true;
    public bool SsdEmulation { get; set; } = true;
}

public class ProxmoxUpdateNicRequest
{
    public string NicKey { get; set; } = "net0";
    public string Model { get; set; } = "virtio";
    public string? MacAddress { get; set; }
    public string Bridge { get; set; } = "vmbr0";
    public int? VlanTag { get; set; }
    public bool Firewall { get; set; }
    public bool LinkDown { get; set; }
}

public class ProxmoxUpdateOptionsRequest
{
    public bool StartOnBoot { get; set; }
    public bool QemuAgentEnabled { get; set; }
    public string CdRomKey { get; set; } = "ide2";
    public string? IsoVolume { get; set; }
    public bool RebootNow { get; set; }
}

public class ProxmoxVmSnapshotInfo
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? Parent { get; set; }
    public DateTime? SnapTimeUtc { get; set; }
    public bool HasVmState { get; set; }
}

public class ProxmoxBackupStorageInfo
{
    public string Storage { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public long AvailBytes { get; set; }
    public long TotalBytes { get; set; }
    public bool IsPbs => Type.Equals("pbs", StringComparison.OrdinalIgnoreCase);
}

public class ProxmoxVmBackupInfo
{
    public string VolId { get; set; } = string.Empty;
    public string Storage { get; set; } = string.Empty;
    public string Format { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTime? CreatedAtUtc { get; set; }
    public string Notes { get; set; } = string.Empty;
    public bool Protected { get; set; }
    public bool IsPbs { get; set; }
}

public class ProxmoxIsoInfo
{
    public string VolId { get; set; } = string.Empty;
    public string Storage { get; set; } = string.Empty;
    public string Filename { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
}

public class ProxmoxNodeBuildResources
{
    public Guid NodeId { get; set; }
    public string NodeName { get; set; } = string.Empty;
    public int SuggestedVmId { get; set; } = 9020;
    public List<ProxmoxStorageInfo> IsoStorages { get; set; } = new();
    public List<ProxmoxStorageInfo> ImageStorages { get; set; } = new();
    public List<string> Bridges { get; set; } = new();
    public List<ProxmoxIsoInfo> Isos { get; set; } = new();
}

public class ProxmoxTaskStatusInfo
{
    public string Upid { get; set; } = string.Empty;
    public string Status { get; set; } = "running";
    public string? ExitStatus { get; set; }
    public string? LogTail { get; set; }
    public bool IsRunning => Status.Equals("running", StringComparison.OrdinalIgnoreCase);
    public bool IsOk => !IsRunning && string.Equals(ExitStatus, "OK", StringComparison.OrdinalIgnoreCase);
}

public class ProxmoxCreateBuilderVmRequest
{
    public int VmId { get; set; }
    public string Name { get; set; } = string.Empty;
    public Enums.OsFamily OsFamily { get; set; } = Enums.OsFamily.Windows;
    public int CpuCores { get; set; } = 4;
    public int MemoryMb { get; set; } = 8192;
    public int DiskGb { get; set; } = 60;
    public string DiskStorage { get; set; } = string.Empty;
    public string Bridge { get; set; } = "vmbr0";
    public string IsoVolume { get; set; } = string.Empty;
    public string? VirtIoIsoVolume { get; set; }
    public bool UseUefi { get; set; } = true;
    public bool UseTpm { get; set; } = true;
    public string? Description { get; set; }
}

public class ProxmoxBuilderVmSummary
{
    public Guid NodeId { get; set; }
    public string NodeName { get; set; } = string.Empty;
    public Guid ClusterId { get; set; }
    public string ClusterName { get; set; } = string.Empty;
    public int VmId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Status { get; set; } = "stopped";
    public int MaxCpu { get; set; }
    public long MaxMemBytes { get; set; }
    public long MaxDiskBytes { get; set; }
}

public class ProxmoxTemplateImportCandidate
{
    public Guid ClusterId { get; set; }
    public string ClusterName { get; set; } = string.Empty;
    public Guid NodeId { get; set; }
    public string NodeName { get; set; } = string.Empty;
    public int VmId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int MaxCpu { get; set; }
    public long MaxMemBytes { get; set; }
    public long MaxDiskBytes { get; set; }
    public bool AlreadyRegistered { get; set; }
    public Enums.OsFamily SuggestedOsFamily { get; set; } = Enums.OsFamily.Linux;
    public Enums.TemplateProvisioningMethod SuggestedProvisioningMethod { get; set; } = Enums.TemplateProvisioningMethod.CloudInit;
    public string SuggestedDefaultUsername { get; set; } = "ubuntu";
    public string SuggestedSlug { get; set; } = string.Empty;
}

public class FinalizeBuilderVmRequest
{
    public Guid NodeId { get; set; }
    public int VmId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? Description { get; set; }
    public Enums.OsFamily OsFamily { get; set; } = Enums.OsFamily.Windows;
    public string? OsVersion { get; set; }
    public string? Edition { get; set; }
    public Enums.TemplateProvisioningMethod ProvisioningMethod { get; set; } = Enums.TemplateProvisioningMethod.CloudbaseInit;
    public string DefaultUsername { get; set; } = "Administrator";
    public int MinCpuCores { get; set; } = 2;
    public int MinMemoryMb { get; set; } = 4096;
    public int MinDiskGb { get; set; } = 50;
    public decimal LicenseMonthlyPrice { get; set; } = 0m;
    public bool AttachCloudInitDrive { get; set; } = true;
    public bool QueueClusterSync { get; set; } = true;
}

public class ImportProxmoxTemplateRequest
{
    public Guid ClusterId { get; set; }
    public int VmId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? Description { get; set; }
    public Enums.OsFamily OsFamily { get; set; } = Enums.OsFamily.Linux;
    public string? OsVersion { get; set; }
    public string? Edition { get; set; }
    public Enums.TemplateProvisioningMethod ProvisioningMethod { get; set; } = Enums.TemplateProvisioningMethod.CloudInit;
    public string DefaultUsername { get; set; } = "ubuntu";
    public int MinCpuCores { get; set; } = 1;
    public int MinMemoryMb { get; set; } = 512;
    public int MinDiskGb { get; set; } = 10;
    public decimal LicenseMonthlyPrice { get; set; } = 0m;
}
