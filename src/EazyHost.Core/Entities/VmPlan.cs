namespace EazyHost.Core.Entities;

public class VmPlan
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int CpuCores { get; set; }
    public int MemoryMb { get; set; }
    public int DiskGb { get; set; }
    public int BandwidthGb { get; set; } = 1000;
    public decimal MonthlyPrice { get; set; }
    public bool IsPopular { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; } = 0;
}
