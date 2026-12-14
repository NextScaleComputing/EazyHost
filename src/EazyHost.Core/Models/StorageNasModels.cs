using EazyHost.Core.Enums;

namespace EazyHost.Core.Models;

public class NasTelemetryStatus
{
    public bool IsOnline { get; set; }
    public string? Hostname { get; set; }
    public string? Model { get; set; }
    public string? Version { get; set; }
    public double CpuUsagePercent { get; set; }
    public long MemoryUsedBytes { get; set; }
    public long MemoryTotalBytes { get; set; }
    public double? SystemTemperatureC { get; set; }
    public long UptimeSeconds { get; set; }
    public long TotalCapacityBytes => Pools.Sum(p => p.TotalBytes);
    public long UsedCapacityBytes => Pools.Sum(p => p.UsedBytes);
    public List<NasPoolInfo> Pools { get; set; } = new();
    public List<NasShareInfo> Shares { get; set; } = new();
    public List<NasDiskInfo> Disks { get; set; } = new();
    public string? ErrorMessage { get; set; }
}

public class NasPoolInfo
{
    public string Name { get; set; } = string.Empty;
    public string Status { get; set; } = "ONLINE";
    public string? RaidType { get; set; }
    public long UsedBytes { get; set; }
    public long TotalBytes { get; set; }
    public long AvailBytes { get; set; }
}

public class NasShareInfo
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public StorageProtocol Protocol { get; set; } = StorageProtocol.Nfs;
    public string? Comment { get; set; }
    public bool Enabled { get; set; } = true;
}

public class NasDiskInfo
{
    public string Name { get; set; } = string.Empty;
    public string? Model { get; set; }
    public string? Serial { get; set; }
    public long SizeBytes { get; set; }
    public double? TemperatureC { get; set; }
    public string HealthStatus { get; set; } = "Healthy";
    public string? DiskType { get; set; }
}
