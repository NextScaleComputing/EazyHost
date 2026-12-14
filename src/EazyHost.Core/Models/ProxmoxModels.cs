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
    public string? ErrorMessage { get; set; }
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
    public int? ClusterId { get; set; }
    public int? ProxmoxNodeId { get; set; }
    public int? ProjectId { get; set; }
    public int? IpGroupId { get; set; }
    public int VmPlanId { get; set; }
    public int OsTemplateId { get; set; }
    public string Hostname { get; set; } = string.Empty;
    public string RootPassword { get; set; } = string.Empty;
    public string? SshPublicKey { get; set; }
}

public class VmRebuildRequest
{
    public int OsTemplateId { get; set; }
    public string RootPassword { get; set; } = string.Empty;
    public string? SshPublicKey { get; set; }
}

public class ProvisioningPayload
{
    public string? RootPassword { get; set; }
    public string? SshPublicKey { get; set; }
    public int? NewOsTemplateId { get; set; }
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
