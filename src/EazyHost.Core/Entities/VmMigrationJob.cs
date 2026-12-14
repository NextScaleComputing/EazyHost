using System.ComponentModel.DataAnnotations.Schema;
using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

[Table("VmMigrationJobs")]
public class VmMigrationJob
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid SourceNodeId { get; set; }
    public ProxmoxNode SourceNode { get; set; } = null!;

    public Guid? SourceVirtualMachineId { get; set; }
    public VirtualMachine? SourceVirtualMachine { get; set; }

    public string SourceExternalVmId { get; set; } = string.Empty;
    public string SourceVmName { get; set; } = string.Empty;

    public Guid TargetNodeId { get; set; }
    public ProxmoxNode TargetNode { get; set; } = null!;

    public Guid? TargetVirtualMachineId { get; set; }
    public VirtualMachine? TargetVirtualMachine { get; set; }

    public int? TargetProxmoxVmId { get; set; }
    public string TargetVmName { get; set; } = string.Empty;
    public string TargetStorage { get; set; } = "local-lvm";
    public string TargetBridge { get; set; } = "vmbr0";
    public int? TargetVlanTag { get; set; }
    public string StagingPath { get; set; } = "/var/lib/vz/import";

    public VmMigrationGuestProfile GuestProfile { get; set; } = VmMigrationGuestProfile.WindowsSafe;
    public bool PreserveMacAddress { get; set; }
    public bool AutoStartTarget { get; set; }
    public Guid? ProjectId { get; set; }

    public int? OverrideCpuCores { get; set; }
    public int? OverrideMemoryMb { get; set; }

    public int SourceGeneration { get; set; } = 2;
    public int ResolvedCpuCores { get; set; }
    public int ResolvedMemoryMb { get; set; }
    public bool SourceSecureBoot { get; set; }
    public bool SourceTpmEnabled { get; set; }

    public VmMigrationStatus Status { get; set; } = VmMigrationStatus.Queued;
    public VmMigrationStage Stage { get; set; } = VmMigrationStage.Queued;
    public string? StatusMessage { get; set; }
    public int ProgressPercent { get; set; }
    public int CurrentDiskIndex { get; set; }
    public int TotalDiskCount { get; set; }
    public long BytesTransferred { get; set; }
    public long TotalBytes { get; set; }
    public double TransferRateMbps { get; set; }

    public bool CancelRequested { get; set; }
    public string? ExportSessionId { get; set; }
    public string? TriggeredByUserId { get; set; }
    public ApplicationUser? TriggeredByUser { get; set; }

    public string? LogOutput { get; set; }
    public string? ErrorMessage { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
