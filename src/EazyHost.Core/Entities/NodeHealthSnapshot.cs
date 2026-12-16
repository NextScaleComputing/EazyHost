namespace EazyHost.Core.Entities;

public class NodeHealthSnapshot
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ProxmoxNodeId { get; set; }
    public ProxmoxNode ProxmoxNode { get; set; } = null!;

    public bool IsOnline { get; set; }
    public double CpuUsagePercent { get; set; }
    public double MemoryUsagePercent { get; set; }
    public long MemoryUsedBytes { get; set; }
    public long MemoryTotalBytes { get; set; }
    public double StorageUsagePercent { get; set; }
    public long StorageUsedBytes { get; set; }
    public long StorageTotalBytes { get; set; }
    public long UptimeSeconds { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime RecordedAtUtc { get; set; } = DateTime.UtcNow;
}
