using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

public class ProvisioningJob
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid VirtualMachineId { get; set; }
    public VirtualMachine VirtualMachine { get; set; } = null!;

    public ProvisioningJobType JobType { get; set; }
    public ProvisioningJobStatus Status { get; set; } = ProvisioningJobStatus.Queued;
    public string? ProxmoxUpid { get; set; }
    public string? PayloadJson { get; set; }
    public string? ErrorMessage { get; set; }
    public int Attempts { get; set; } = 0;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}
